// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// The panel that asks the pending question: a title, a prompt, whatever the game's board adds (options, texts, sliders)
/// and the answers. It never leaves the screen: long texts scroll between its title and its answers. On the compact board
/// it stands on the bottom edge, with a card big beside it when the question is about one, and can be put away to look at
/// the table.
/// </summary>
public abstract partial class BoardScreen
{
    protected readonly Label _stepLabel = BoardStyle.MakeTitle("", 20);

    /// <summary>Online: time left for the pending decision before the computer makes it.</summary>
    protected readonly Label _decisionTimer = BoardStyle.MakeLabel("", 14, BoardStyle.Attacking, bold: true);

    protected readonly PanelContainer _actionPanel = new();

    protected readonly Label _prompt = BoardStyle.MakeLabel("", 15);

    protected readonly HFlowContainer _actionButtons = new();
    protected readonly VBoxContainer _actionExtra = new();
    protected readonly VBoxContainer _actionBox = new();
    /// <summary>
    /// The panel's prompt and texts, between its title and its answers: past the height the panel has room for they scroll,
    /// so a long text never pushes the answers off the screen (see <c>FitPanelHeight</c>).
    /// </summary>
    protected readonly ScrollContainer _actionScroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };

    /// <summary>The room the compact board's column at the right edge takes: its width, and where it ends from the top.</summary>
    protected virtual Vector2 SideColumn => Vector2.Zero;

    protected void BuildActionPanelFrame()
    {
        // Action panel: right side of the bottom half, clear of both players' zone piles.
        _actionPanel.AnchorLeft = 1; _actionPanel.AnchorRight = 1; _actionPanel.AnchorTop = 0.75f; _actionPanel.AnchorBottom = 0.75f;
        _actionPanel.GrowHorizontal = GrowDirection.Begin;
        _actionPanel.ZIndex = BoardStyle.Z.ActionPanel;
        _actionPanel.GrowVertical = GrowDirection.Both;
        _actionPanel.OffsetRight = -16;
        _actionPanelBox = BoardStyle.DialogBox(PanelKind.Modal, new Color(0.06f, 0.06f, 0.07f, 0.92f), 10, BoardStyle.PanelBorder, 1, artPadding: 14);
        _actionPanel.AddThemeStyleboxOverride("panel", _actionPanelBox);
        var actionBox = _actionBox;
        actionBox.AddThemeConstantOverride("separation", 6);
        _stepLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _prompt.HorizontalAlignment = HorizontalAlignment.Center;
        _actionButtons.Alignment = FlowContainer.AlignmentMode.Center;
        _actionButtons.AddThemeConstantOverride("h_separation", 8);
        _actionButtons.AddThemeConstantOverride("v_separation", 4);
        _decisionTimer.HorizontalAlignment = HorizontalAlignment.Center;
        _decisionTimer.Visible = false;
        actionBox.AddChild(_decisionTimer);
        actionBox.AddChild(_stepLabel);
        _actionExtra.AddThemeConstantOverride("separation", 6);
        var actionText = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        actionText.AddThemeConstantOverride("separation", 6);
        actionText.AddChild(_prompt);
        actionText.AddChild(_actionExtra);
        _actionScroll.AddChild(actionText);
        // Texts that change while the panel is up (a payment, a count) refit its height.
        actionText.MinimumSizeChanged += () =>
        {
            if (_panelFitQueued) return;
            _panelFitQueued = true;
            Callable.From(() => { _panelFitQueued = false; if (_actionPanel.Visible) FitPanelHeightNow(); }).CallDeferred();
        };
        // The right stick scrolls the texts while the focus is on an answer.
        _actionBox.SetMeta(Arcanum.UI.ScrollGestures.ScrollsMeta, _actionScroll);
        actionBox.AddChild(_actionScroll);
        actionBox.AddChild(_actionButtons);
        _actionPanel.AddChild(actionBox);
        BuildPanelTab();
        AddChild(_actionPanel);
        // The compact board shows the card the question is about big, beside the panel.
        _actionCard.ZIndex = BoardStyle.Z.ActionPanel;
        AddChild(_actionCard);
        // Shown again as it was (after an announcement, say): its answer takes the focus again.
        Arcanum.UI.PadFocus.OfferWhenShown(_actionPanel, PanelAnswer);
    }

    /// <summary>Whether the player put this question's panel away.</summary>
    protected bool IsPanelAway(object? question)
    {
        if (!ReferenceEquals(_panelAwayFor, question)) _panelAwayFor = null;
        return _compact && _panelAwayFor is not null;
    }

    /// <summary>After the panel is built: the small button in its place, if it was put away.</summary>
    /// <param name="text">What the button says the question is.</param>
    protected void ShowPanelTab(string text)
    {
        // With the card large beside it, the panel has its own "See table".
        _panelHide.Visible = _compact && !_actionCard.Visible;
        _panelTabBox.Visible = _panelAway;
        if (!_panelAway) return;
        _actionCard.Visible = false;
        _panelTabText = text;
        _panelTab.Text = _panelTabText;
        // Under the column at the right, where it covers no card; without a column, in the corner the panel left.
        bool column = SideColumn != Vector2.Zero;
        var size = new Vector2(column ? SideColumn.X : _panelTab.GetCombinedMinimumSize().X + 16, 48);
        _panelTab.Size = size;
        _panelTabBox.Position = new Vector2(Size.X - 8 - size.X, column ? Mathf.Min(SideColumn.Y + 8, Size.Y - 8 - size.Y) : Size.Y - 8 - size.Y);
        Arcanum.UI.PadFocus.Offer(_panelTabBox, _panelTab);
    }

    /// <summary>The panel's rich texts and how to write them at a size (big, small), for <see cref="ScalePanelText"/>.</summary>
    protected readonly Dictionary<RichTextLabel, (Func<int, int, string> Text, int Big, int Small)> _panelRichTexts = new();

    /// <summary>A text in two sizes on one line (big words, then small ones), wrapping, that the panel scales with its other text.</summary>
    protected void AddPanelRichText(Func<int, int, string> text, int big, int small, bool large)
    {
        var rich = new RichTextLabel
        {
            BbcodeEnabled = true, FitContent = true, ScrollActive = false, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(large ? 0 : 360, 0), Text = text(big, small),
        };
        rich.AddThemeColorOverride("default_color", BoardStyle.Text);
        _panelRichTexts[rich] = (text, big, small);
        _actionExtra.AddChild(rich);
    }

    /// <summary>A full-width option button in the panel's extra area (long choices).</summary>
    protected Button AddChoiceButton(string text, Action onPressed)
    {
        var button = BoardStyle.MakeModalButton(text, size: _compact ? 17 : 15);
        // Long texts (a mode, an ability) get a wider button and wrap onto more lines instead of being cut.
        button.CustomMinimumSize = new Vector2(text.Length > 40 ? 520 : 320, _compact ? 40 : 34);
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        button.Alignment = HorizontalAlignment.Left;
        button.Pressed += () =>
        {
            if (!HasQuestion) return;
            onPressed();
            if (!HasQuestion) _actionPanel.Visible = false;
        };
        _actionExtra.Visible = true;
        _actionExtra.AddChild(button);
        return button;
    }

    protected Button AddButton(string text, Action onPressed, bool primary = false)
    {
        // Answers are plain text with a gold line between them; the default one is gold.
        if (_actionButtons.GetChildren().Any(c => !c.IsQueuedForDeletion())) _actionButtons.AddChild(BoardStyle.MakeModalSeparator());
        var button = BoardStyle.MakeModalButton(text, primary, _compact ? 20 : 18);
        button.CustomMinimumSize = new Vector2(80, 36);
        button.Pressed += () =>
        {
            if (!HasQuestion) return;
            onPressed();
            if (!HasQuestion) _actionPanel.Visible = false; // wait for the engine's next question
        };
        _actionButtons.AddChild(button);
        if (primary) _primaryAction = button;
        return button;
    }

    /// <summary>The prompt's default answer (where a controller's focus starts).</summary>
    protected Button? _primaryAction;

    /// <summary>
    /// Where a controller's focus starts in the panel: the default answer, else the first one that can be given, else the
    /// default one all the same (never the button that puts the panel away).
    /// </summary>
    protected Control? PanelAnswer() =>
        _primaryAction is { Disabled: false } ? _primaryAction
        : _actionBox.FindChildren("*", nameof(Button), true, false).OfType<Button>()
            .FirstOrDefault(b => !b.Disabled && b.IsVisibleInTree() && !b.IsQueuedForDeletion()) ?? _primaryAction;

    /// <summary>Where the list of players ends, at the left.</summary>
    protected const float PlayerListRight = 196;

    protected bool _compact;

    /// <summary>The action panel's usual frame (the full board's).</summary>
    protected StyleBox? _actionPanelBox;

    /// <summary>The compact board's frame: a thin line, so the panel's room goes to its text.</summary>
    protected static readonly StyleBoxFlat CompactPanelBox = MakeCompactPanelBox();

    /// <summary>The card the question is about, drawn big beside the compact board's panel.</summary>
    protected readonly CardNode _actionCard = new()
    {
        SharpImage = true, ShowCounterBadge = false, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
    };

    /// <summary>
    /// The question whose panel (or large view) the player put away to look at the board; it shows as a small button under
    /// the step column until it's pressed or the question is answered (a card may be picked or played meanwhile).
    /// </summary>
    protected object? _panelAwayFor;

    /// <summary>The panel put away: a small button that brings it back.</summary>
    protected readonly Button _panelTab = BoardStyle.MakeButton("", 15, compact: true, plain: true);

    /// <summary>In the panel's corner: puts it away.</summary>
    protected readonly Button _panelHide = BoardStyle.MakeButton("–", 16, compact: true, plain: true);

    protected readonly Control _panelTabBox = new() { MouseFilter = MouseFilterEnum.Ignore };

    private string _panelTabText = "";

    protected void BuildPanelTab()
    {
        _panelHide.Visible = false;
        _panelHide.CustomMinimumSize = new Vector2(30, 24);
        _panelHide.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _panelHide.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _panelHide.TooltipText = Loc.T("See table");
        _panelHide.AddThemeStyleboxOverride("normal", BoardStyle.Box(new Color(1, 1, 1, 0.06f), 8, Arcanum.UI.UiArt.Gold with { A = 0.6f }, 1));
        _panelHide.Pressed += () => { if (Match?.Question is { } question) PutPanelAway(question); };
        _actionPanel.AddChild(_panelHide);

        _panelTabBox.Visible = false;
        _panelTabBox.ZIndex = BoardStyle.Z.ActionPanel;
        _panelTab.TooltipText = Loc.T("Show the question");
        var box = BoardStyle.Box(new Color(0.06f, 0.06f, 0.07f, 0.95f), 8, Arcanum.UI.UiArt.Gold, 2);
        var lit = BoardStyle.Box(new Color("26272c"), 8, Arcanum.UI.UiArt.Gold, 2);
        _panelTab.AddThemeStyleboxOverride("normal", box);
        _panelTab.AddThemeStyleboxOverride("hover", lit);
        _panelTab.AddThemeStyleboxOverride("pressed", lit);
        _panelTab.AddThemeColorOverride("font_color", BoardStyle.Playable);
        _panelTab.Pressed += BringPanelBack;
        _panelTabBox.AddChild(_panelTab);
        AddChild(_panelTabBox);
    }

    protected void PutPanelAway(object question)
    {
        _panelAwayFor = question;
        Refresh();
    }

    protected void BringPanelBack()
    {
        _panelAwayFor = null;
        Refresh();
    }

    protected bool _panelAway;

    /// <summary>The time left to answer, in online games, on the panel put away too.</summary>
    protected void ShowPanelTabTime(int left)
    {
        if (_panelTabBox.Visible) _panelTab.Text = left >= 0 ? $"{_panelTabText.Replace('\n', ' ')}\n{left / 60}:{left % 60:00}" : _panelTabText;
    }

    protected static StyleBoxFlat MakeCompactPanelBox()
    {
        var box = BoardStyle.Box(new Color(0.06f, 0.06f, 0.07f, 0.95f), 8, Arcanum.UI.UiArt.Gold with { A = 0.55f }, 1);
        box.SetContentMarginAll(20);
        return box;
    }

    /// <summary>Shows <paramref name="card"/> big beside the action panel (placed by <see cref="PlaceActionPanel"/>).</summary>
    protected CardFace? _actionCardFace;

    protected void ShowActionCard(CardFace card)
    {
        _actionCardFace = RealFace(card);
        _actionCard.Visible = true;
    }

    /// <summary>
    /// Places the action panel for the view in use. The full board keeps it at the right of the bottom half. The compact
    /// board stands it on the bottom edge left of the step column, so it grows upward and never leaves the screen, with a
    /// thin frame and bigger text. With a card to show big it is half the screen wide (wider when its text
    /// needs it) and the question's card stands big at its left, always a gap away from it: when the card would
    /// get too small to read, the panel's text gets smaller first, then the card.
    /// </summary>
    protected void PlaceActionPanel()
    {
        _actionPanel.AddThemeStyleboxOverride("panel", _compact ? CompactPanelBox : _actionPanelBox);
        _prompt.AddThemeFontSizeOverride("font_size", _compact ? 20 : 15);
        _stepLabel.AddThemeFontSizeOverride("font_size", _compact ? 24 : 20);
        // Kept for both boards' sizes (ScalePanelText starts from these).
        _prompt.SetMeta(PanelFontSize, _compact ? 20 : 15);
        _stepLabel.SetMeta(PanelFontSize, _compact ? 24 : 20);
        ScalePanelText(1);
        // The button that puts the panel away stands in its corner: the title keeps clear of it (on both sides, to stay centred).
        _stepLabel.CustomMinimumSize = Vector2.Zero;
        if (_compact && !_actionCard.Visible)
            _stepLabel.CustomMinimumSize = new Vector2(_stepLabel.GetCombinedMinimumSize().X + 2 * (_panelHide.GetCombinedMinimumSize().X + 8), 0);
        if (!_compact)
        {
            FitButtons(float.MaxValue); // the full board's answers stay on one line
            _actionCard.Visible = false;
            _actionPanel.AnchorLeft = _actionPanel.AnchorRight = 1;
            _actionPanel.AnchorTop = _actionPanel.AnchorBottom = 0.75f;
            _actionPanel.GrowHorizontal = GrowDirection.Begin;
            _actionPanel.GrowVertical = GrowDirection.Both;
            _actionPanel.OffsetLeft = _actionPanel.OffsetRight = -16;
            _actionPanel.OffsetTop = _actionPanel.OffsetBottom = 0;
            FitPanelHeight();
            return;
        }
        float margin = PanelMargin;
        // Between the card and the panel.
        const float gap = 16;
        float right = -SideColumn.X - 16;
        _actionPanel.AnchorLeft = _actionPanel.AnchorRight = 1;
        _actionPanel.AnchorTop = _actionPanel.AnchorBottom = 1;
        _actionPanel.GrowHorizontal = GrowDirection.Begin;
        _actionPanel.GrowVertical = GrowDirection.Begin;
        _actionPanel.OffsetRight = right;
        _actionPanel.OffsetTop = _actionPanel.OffsetBottom = -margin;
        if (!_actionCard.Visible)
        {
            // As wide as its text; wrapped text (rules text, a list) wraps at under half the screen.
            FitButtons(Size.X * 0.5f);
            float own = WrapPanelText(0);
            float wide = own > 0 ? Mathf.Max(own, Mathf.Min(Size.X * 0.45f, Size.X + right - (PlayerListRight + margin))) : own;
            if (WrapPanelText(wide) > 0) _actionPanel.OffsetLeft = right - wide;
            else _actionPanel.OffsetLeft = right;
            FitPanelHeight();
            return;
        }

        // The room from the list of players to the step column, shared by the card, the gap and the panel. The panel takes
        // half the screen, or what its text needs; the card the rest. A card shorter than this is hard to read: the
        // panel's text gets smaller (down to the last step) before the card does.
        float room = Size.X + right - (PlayerListRight + margin);
        // The card stands as tall as the approved handheld mockup draws it (256 of 720), not as tall as the room allows: the
        // table stays in view.
        float tallest = Mathf.Min(Size.Y - 2 * margin, Size.Y * 256f / 720f), readable = Mathf.Min((Size.Y - 2 * margin) * 0.6f, tallest);
        float CardHeight(float panelWidth) => Mathf.Min(tallest, (room - panelWidth - gap) * BoardStyle.PreviewSize.Y / BoardStyle.PreviewSize.X);
        float width = 0;
        foreach (var scale in new[] { 1f, 0.9f, 0.8f, 0.7f })
        {
            ScalePanelText(scale);
            // Its own width, as its text lays out now (the panel is never narrower than that, whatever its offsets say).
            // The text gets smaller before the answers go on two lines.
            FitButtons(scale > 0.7f ? float.MaxValue : Size.X * 0.5f);
            WrapPanelText(0);
            float needed = _actionPanel.GetCombinedMinimumSize().X;
            width = Mathf.Max(needed, Mathf.Min(Size.X / 2, room - gap - readable * BoardStyle.PreviewSize.X / BoardStyle.PreviewSize.Y));
            if (CardHeight(width) >= readable) break;
        }
        _actionPanel.OffsetLeft = right - width;
        WrapPanelText(width);
        FitPanelHeight();

        // The card: as big as the room left of the panel allows, its foot on the same line.
        float height = Mathf.Max(0, CardHeight(width));
        var size = new Vector2(height * BoardStyle.PreviewSize.X / BoardStyle.PreviewSize.Y, height);
        _actionCard.AnchorLeft = _actionCard.AnchorRight = 1;
        _actionCard.AnchorTop = _actionCard.AnchorBottom = 1;
        _actionCard.OffsetRight = right - width - gap;
        _actionCard.OffsetLeft = _actionCard.OffsetRight - size.X;
        _actionCard.OffsetBottom = -margin;
        _actionCard.OffsetTop = -margin - size.Y;
        _actionCard.Size = size;
        if (_actionCardFace is { } shown) _actionCard.Setup(shown, showCostPips: false); // after sizing: its sharp picture is made at this size
    }

    /// <summary>
    /// Gives the panel's wrapping labels the width they will have in a panel <paramref name="width"/> wide; with 0 they are
    /// left out while the panel's own width is measured (a wrapping label is as wide as it is given, so it would keep the
    /// width it had). Returns the panel's own width when it has wrapping labels, else 0.
    /// </summary>
    protected float WrapPanelText(float width)
    {
        var wrapping = _actionBox.FindChildren("*", "Label", true, false).OfType<Label>()
            .Where(l => l.AutowrapMode != TextServer.AutowrapMode.Off && !l.IsQueuedForDeletion()).ToList();
        if (wrapping.Count == 0) return 0;
        if (width <= 0)
        {
            var shown = wrapping.Where(l => l.Visible).ToList();
            foreach (var label in shown) label.Visible = false;
            float own = _actionPanel.GetCombinedMinimumSize().X;
            foreach (var label in shown) label.Visible = true;
            return Mathf.Max(own, 1);
        }
        var box = (StyleBox)_actionPanel.GetThemeStylebox("panel");
        float inner = Mathf.Max(0, width - box.GetMargin(Side.Left) - box.GetMargin(Side.Right));
        foreach (var label in wrapping) label.CustomMinimumSize = new Vector2(inner, label.CustomMinimumSize.Y);
        return _actionPanel.GetCombinedMinimumSize().X;
    }

    /// <summary>
    /// Keeps the answers on one line while that line fits in a panel <paramref name="cap"/> wide; past that they go on
    /// more lines (the row is a flow, whose own width is only its widest answer).
    /// </summary>
    protected void FitButtons(float cap)
    {
        var box = (StyleBox)_actionPanel.GetThemeStylebox("panel");
        var children = _actionButtons.GetChildren().OfType<Control>().Where(c => !c.IsQueuedForDeletion() && c.Visible).ToList();
        _actionButtons.CustomMinimumSize = Vector2.Zero;
        float line = children.Sum(c => c.GetCombinedMinimumSize().X) + Math.Max(0, children.Count - 1) * _actionButtons.GetThemeConstant("h_separation");
        _actionButtons.CustomMinimumSize = new Vector2(Mathf.Min(line, cap - box.GetMargin(Side.Left) - box.GetMargin(Side.Right)), 0);
    }

    /// <summary>
    /// Sets the panel's height to what its content needs now: a Control keeps the size it had (a long text a moment ago),
    /// so without this the panel only ever grows, up and off the screen. Never taller than the screen: past that its texts
    /// scroll between its title and its answers, which stay in sight.
    /// </summary>
    protected void FitPanelHeight()
    {
        FitPanelHeightNow();
        // A wrapping label knows its height at its new width only after the next layout: fitted again then.
        int fit = ++_panelFits, frames = 0;
        GetTree().ProcessFrame += Again;
        void Again()
        {
            if (fit != _panelFits || ++frames >= 2 || !IsInstanceValid(this)) GetTree().ProcessFrame -= Again;
            if (fit == _panelFits && IsInstanceValid(this)) FitPanelHeightNow();
        }
    }

    protected int _panelFits;

    protected bool _panelFitQueued;

    /// <summary>Space kept between the panel and the screen's top and bottom edges.</summary>
    protected float PanelMargin => _compact ? 12 : 16;

    protected void FitPanelHeightNow()
    {
        float margin = PanelMargin;
        var text = _actionScroll.GetChild<Control>(0);
        // The panel without its texts (title, answers, frame), then the texts up to the room left.
        _actionScroll.CustomMinimumSize = Vector2.Zero;
        float rest = _actionPanel.GetCombinedMinimumSize().Y;
        float room = Size.Y - 2 * margin - rest;
        float texts = Mathf.Min(text.GetCombinedMinimumSize().Y, Mathf.Max(48, room));
        _actionScroll.CustomMinimumSize = new Vector2(0, texts);
        float height = _actionPanel.GetCombinedMinimumSize().Y;
        if (_compact)
        {
            // Standing on the bottom edge.
            _actionPanel.OffsetBottom = -margin;
            _actionPanel.OffsetTop = -margin - height;
        }
        else
        {
            // Centred on three quarters of the screen's height, moved up as far as it must to stay on it.
            float anchor = Size.Y * 0.75f;
            float centre = Mathf.Max(margin + height / 2, Mathf.Min(anchor, Size.Y - margin - height / 2));
            _actionPanel.OffsetTop = centre - height / 2 - anchor;
            _actionPanel.OffsetBottom = _actionPanel.OffsetTop + height;
        }
    }

    /// <summary>The size a control of the action panel was made with (see <see cref="ScalePanelText"/>).</summary>
    protected const string PanelFontSize = "panel_font_size";

    /// <summary>
    /// Sizes the action panel's text (labels and buttons) to <paramref name="scale"/> of the size it was made with
    /// (kept on each control the first time, so scaling again starts from it).
    /// </summary>
    protected void ScalePanelText(float scale)
    {
        foreach (var node in _actionBox.FindChildren("*", "", true, false))
        {
            if (node is not (Label or Button) || node is not Control control) continue;
            if (!control.HasMeta(PanelFontSize)) control.SetMeta(PanelFontSize, control.GetThemeFontSize("font_size"));
            int size = control.GetMeta(PanelFontSize).AsInt32();
            control.AddThemeFontSizeOverride("font_size", Mathf.Max(10, Mathf.RoundToInt(size * scale)));
        }
        foreach (var (rich, (text, big, small)) in _panelRichTexts)
            if (IsInstanceValid(rich)) rich.Text = text(Mathf.Max(10, Mathf.RoundToInt(big * scale)), Mathf.Max(10, Mathf.RoundToInt(small * scale)));
    }
}
