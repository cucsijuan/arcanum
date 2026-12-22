// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Engine.Core;
using Arcanum.Engine.Rules;
using Arcanum.Engine.Views;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// The compact board, for small screens (handheld consoles, phones): one table large at a time. On this screen's own
/// turn its table takes most of the screen, and a strip along the top keeps the other players' permanents in sight; on
/// another player's turn that player's table takes most of it, and a strip along the bottom
/// keeps this screen's permanents and piles in sight (its hand opens on demand). A list of the players at the left
/// shows anyone's table; their life totals in it stand for the life counters of the tables not shown (choosing a
/// player to attack or target).
/// </summary>
public partial class GameBoard
{
    /// <summary>Where the line between the shown table and this screen's strip sits (the strip with its hand open, and without).</summary>
    private const float StripDivider = 0.66f, StripWithHandDivider = 0.5f;

    /// <summary>Where the strip of the other players' tables ends, above this screen's own table on its turn.</summary>
    private const float TopStripDivider = 1 - StripDivider;

    /// <summary>
    /// How tall a side is at its cards' usual size (half of the board's usual 1080 points): a side with more or less room than that
    /// draws its cards, hand and piles bigger or smaller, so one table alone on the screen is easier to read.
    /// </summary>
    private const float UsualSideHeight = 540;

    private static float ScaleFor(float height, bool withHand) =>
        Mathf.Clamp(height / (withHand ? UsualSideHeight : UsualSideHeight - 30), 0.6f, 1.5f);

    private bool _compact;

    /// <summary>How much bigger this screen's hand is drawn on its own table.</summary>
    private const float OwnHandScale = 1.3f;

    /// <summary>Where the list of players ends, at the left.</summary>
    private const float PlayerListRight = 196;

    /// <summary>The phase bar starts right of the list of players.</summary>
    private const float PhaseBarLeftOfList = 196;

    /// <summary>A table the player chose in the list; null follows the turn (the active player's table).</summary>
    private PlayerId? _viewed;

    /// <summary>The hand opened in the strip (with the button, or because a decision is about cards in it).</summary>
    private bool _handOpen;

    /// <summary>The turn the view was last laid out for: a new turn shows the new active player's table again.</summary>
    private (int Turn, PlayerId Active)? _compactTurn;

    private readonly VBoxContainer _playerList = new() { Visible = false };
    private readonly StopsPanel _stopsPanel = new() { ZIndex = BoardStyle.Z.Picker };
    private readonly Button _handButton = BoardStyle.MakeButton(Loc.T("Hand"), 14, compact: true);

    /// <summary>The steps of the turn as a column at the right (the compact board's phase bar).</summary>
    private readonly StepTrack _stepTrack = new() { Visible = false };

    /// <summary>Where the step column starts: below the buttons at the top right.</summary>
    private const float StepTrackTop = 300;
    private double _screenCheck;

    private void BuildCompactControls()
    {
        _playerList.AnchorTop = _playerList.AnchorBottom = 0;
        _playerList.OffsetLeft = 8;
        _playerList.OffsetTop = 60;
        _playerList.AddThemeConstantOverride("separation", 6);
        _playerList.ZIndex = BoardStyle.Z.PhaseBar;
        AddChild(_playerList);

        _handButton.Visible = false;
        _handButton.CustomMinimumSize = new Vector2(96, 40);
        _handButton.AnchorTop = _handButton.AnchorBottom = 1;
        _handButton.OffsetLeft = 14; _handButton.OffsetTop = -54; _handButton.OffsetBottom = -14;
        _handButton.ZIndex = BoardStyle.Z.PhaseBar;
        _handButton.Pressed += () =>
        {
            _handOpen = !_handOpen;
            Refresh();
        };
        AddChild(_handButton);

        AddChild(_stopsPanel);
        _phaseBar.PanelRequested += _stopsPanel.Open;

        _stepTrack.AnchorLeft = _stepTrack.AnchorRight = 1;
        _stepTrack.OffsetLeft = -_stepTrack.Size.X - 8;
        _stepTrack.OffsetRight = -8;
        _stepTrack.OffsetTop = StepTrackTop;
        _stepTrack.OffsetBottom = StepTrackTop + _stepTrack.Size.Y;
        _stepTrack.ZIndex = BoardStyle.Z.PhaseBar;
        _stepTrack.PanelRequested += _stopsPanel.Open;
        AddChild(_stepTrack);
    }

    /// <summary>Notices the screen getting smaller or bigger (a console taken out of its dock) and changes the view.</summary>
    private void CheckScreen(double delta)
    {
        _screenCheck -= delta;
        if (_screenCheck > 0 || _areas.Count == 0) return;
        _screenCheck = 0.5;
        if (Settings.CompactBoard != _compact) Refresh();
    }

    /// <summary>
    /// Lays the areas out for the view in use (compact or every table), before they are refreshed: their rows of cards
    /// are laid out within their size.
    /// </summary>
    private void PlaceAreas(GameView view, Decision? decision)
    {
        bool compact = Settings.CompactBoard;
        if (compact != _compact)
        {
            _compact = compact;
            _viewed = null;
            _handOpen = false;
            _compactTurn = null;
            if (!compact) PlaceEveryTable();
        }
        _playerList.Visible = compact;
        // The compact board shows the steps as a column at the right instead of the bar.
        _phaseBar.Visible = !compact;
        _stepTrack.Visible = compact;
        _phaseBar.OffsetLeft = compact ? PhaseBarLeftOfList : 110;
        _phaseBar.OpensPanel = compact; // its markers are too small for a finger: the stops panel instead
        if (!compact)
        {
            _handButton.Visible = false;
            return;
        }

        var turn = (view.TurnNumber, view.ActivePlayer);
        if (_compactTurn != turn)
        {
            _compactTurn = turn;
            _viewed = null;
            _handOpen = false;
        }
        var shown = _viewed ?? view.ActivePlayer;
        bool mine = shown == Bottom;
        // A decision about cards in this screen's hand (discarding, choosing cards from it) opens it.
        bool handWanted = decision is not null && decision.Player == Bottom && decision switch
        {
            SelectCardsDecision => true,
            ChooseCardsDecision c => c.Request.Options.Any(o => o.Zone == Arcanum.Engine.State.Zone.Hand && o.Owner == Bottom),
            _ => false,
        };
        bool handShown = mine || _handOpen || handWanted;
        float divider = handShown ? StripWithHandDivider : StripDivider;

        // On this screen's own table the other players' tables stay in sight as a strip across the top, side by side.
        var across = mine
            ? _areas.Where(a => a.Player != Bottom).OrderBy(a => (a.Player.Value - Bottom.Value + _areas.Count) % _areas.Count).ToList()
            : new List<PlayerArea>();
        foreach (var area in _areas)
        {
            bool isShown = area.Player == shown, isStrip = !mine && area.Player == Bottom;
            int acrossAt = across.IndexOf(area);
            area.Visible = isShown || isStrip || acrossAt >= 0;
            area.OpenEdge = false;
            area.SmallPiles = acrossAt >= 0 && across.Count > 1;
            // This screen's own table alone: its hand bigger (it's the hand being played from), right of the list.
            area.HandScale = isShown && mine ? OwnHandScale : 1;
            area.HandLeftInset = isShown && mine ? PlayerListRight : 0;
            // The rows may take the left side but for the button that opens the hand, or the list of players.
            area.RowsLeftLimit = acrossAt >= 0 && across.Count > 1 ? null : isShown && !mine ? PlayerListRight + 4 : 118;
            area.AnchorLeft = 0; area.AnchorRight = 1;
            area.OffsetLeft = area.OffsetRight = area.OffsetTop = area.OffsetBottom = 0;
            area.RightInset = isShown && !mine ? 64 : 0;
            // An opponent's side drawn small for a crowded table (Compact) gets the whole width here: undone.
            float unCompact = area.Compact ? 1 / 0.7f : 1;
            if (isShown && mine)
            {
                area.AnchorTop = TopStripDivider; area.AnchorBottom = 1;
                area.HideHand = false;
                area.CardScale = ScaleFor(Size.Y * (1 - TopStripDivider), withHand: true);
            }
            else if (isShown)
            {
                area.AnchorTop = 0; area.AnchorBottom = divider;
                area.HideHand = false;
                area.CardScale = unCompact * ScaleFor(Size.Y * divider, withHand: true);
            }
            else if (isStrip)
            {
                area.AnchorTop = divider; area.AnchorBottom = 1;
                area.HideHand = !handShown;
                area.CardScale = ScaleFor(Size.Y * (1 - divider), withHand: handShown);
            }
            else if (acrossAt >= 0)
            {
                // Its hand stays out of the strip (how many cards it holds shows by its name). The strip's own size already
                // makes the cards small: not smaller again for a crowded table.
                area.AnchorLeft = acrossAt / (float)across.Count; area.AnchorRight = (acrossAt + 1) / (float)across.Count;
                area.AnchorTop = 0; area.AnchorBottom = TopStripDivider;
                area.RightInset = acrossAt == across.Count - 1 ? 64 : 0;
                area.HideHand = true;
                area.CardScale = unCompact * ScaleFor(Size.Y * TopStripDivider, withHand: false);
            }
        }
        // The phase bar stays on the line between the tables (at the top of this screen's own table). The stack goes on
        // the table shown large, the one whose turn it usually is, where its cards have room: always near the top.
        float line = mine ? 0.06f : divider;
        _phaseBar.AnchorTop = _phaseBar.AnchorBottom = line;
        _stackView.AnchorTop = _stackView.AnchorBottom = 0.06f;
        _stackView.OffsetLeft = PhaseBarLeftOfList + 10;

        _handButton.Visible = !mine && !handWanted;
        var hand = view.Players[Bottom.Value].Hand;
        _handButton.Text = _handOpen ? Loc.T("Hide hand") : Loc.T($"Hand ({hand.Count})");
        bool playable = decision is PriorityDecision p && p.Player == Bottom && hand.Any(c => UsableNow(p, c.Id));
        _handButton.Modulate = playable && !_handOpen ? BoardStyle.Playable : Colors.White;

        RefreshPlayerList(view, shown, decision);
        PlacePlayerList(onOwnTable: mine);
    }

    /// <summary>
    /// The list of players stands at the top left; on this screen's own table it goes down to its bottom left corner (the
    /// rows of cards keep clear of the sides), so the strip of the other tables across the top has the whole width.
    /// </summary>
    private void PlacePlayerList(bool onOwnTable)
    {
        float height = _playerList.GetCombinedMinimumSize().Y;
        _playerList.AnchorTop = _playerList.AnchorBottom = onOwnTable ? 1 : 0;
        _playerList.OffsetTop = onOwnTable ? -14 - height : 60;
        _playerList.OffsetBottom = _playerList.OffsetTop + height;
    }

    /// <summary>Back to every table at once: this screen's seat across the bottom, the others across the top.</summary>
    private void PlaceEveryTable()
    {
        int count = _areas.Count, opponents = count - 1;
        float divider = AtTable ? TableDivider : 0.5f;
        _phaseBar.AnchorTop = _phaseBar.AnchorBottom = divider;
        _stackView.AnchorTop = _stackView.AnchorBottom = divider;
        _stackView.OffsetLeft = 120;
        foreach (var area in _areas)
        {
            int place = (area.Player.Value - Bottom.Value + count) % count;
            area.Visible = true;
            area.HideHand = false;
            area.SmallPiles = false;
            area.HandScale = 1;
            area.HandLeftInset = 0;
            area.RowsLeftLimit = null;
            area.CardScale = 1;
            area.RightInset = place == opponents ? 64 : 0;
            area.OffsetLeft = area.OffsetRight = area.OffsetTop = area.OffsetBottom = 0;
            if (place == 0)
            {
                area.AnchorLeft = 0; area.AnchorTop = divider; area.AnchorRight = 1; area.AnchorBottom = 1;
            }
            else
            {
                area.AnchorLeft = (place - 1) / (float)opponents; area.AnchorRight = place / (float)opponents;
                area.AnchorTop = 0; area.AnchorBottom = divider;
            }
        }
    }

    /// <summary>
    /// One row per player: their life (picked as a target or attacked, like a life counter) and their name (shows their
    /// table; this screen's own name, or the table shown, goes back to following the turn).
    /// </summary>
    private void RefreshPlayerList(GameView view, PlayerId shown, Decision? decision)
    {
        // Out of the list at once: its height is measured from the rows in it.
        foreach (var child in _playerList.GetChildren())
        {
            _playerList.RemoveChild(child);
            child.QueueFree();
        }
        for (int i = 0; i < view.Players.Count; i++)
        {
            var seat = new PlayerId(i);
            var player = view.Players[i];
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 4);

            var life = BoardStyle.MakeButton(player.Life.ToString(), 16, compact: true, plain: true);
            life.CustomMinimumSize = new Vector2(48, 40);
            life.TooltipText = Loc.T("Life");
            bool pickable = decision is AttackDecision a && a.Defenders.Contains(seat) || decision is TargetDecision t && TargetsPlayer(t, seat);
            if (pickable) life.Modulate = BoardStyle.Playable;
            life.Pressed += () => OnPlayerClicked(seat);
            row.AddChild(life);

            string marks = (seat == view.ActivePlayer ? "▶ " : "") + (player.HasLost ? "✕ " : "");
            var name = BoardStyle.MakeButton(marks + Shorten(player.Name), 14, compact: true, plain: true);
            name.CustomMinimumSize = new Vector2(120, 40);
            name.Alignment = HorizontalAlignment.Left;
            name.TooltipText = Loc.T($"{player.Name}: hand {player.Hand.Count}, library {player.LibraryCount}");
            name.AddThemeColorOverride("font_color", BoardStyle.PlayerColor(i));
            // Flat rows in the player's color (the framed buttons' art doesn't suit a list); the table shown stands out.
            var color = BoardStyle.PlayerColor(i);
            var rest = BoardStyle.Box(seat == shown ? new Color(1, 1, 1, 0.18f) : new Color(0.06f, 0.06f, 0.07f, 0.85f), 6, seat == shown ? color : color.Darkened(0.45f), seat == shown ? 2 : 1);
            var lit = BoardStyle.Box(new Color(1, 1, 1, 0.24f), 6, color, 2);
            foreach (var button in new[] { life, name })
            {
                button.AddThemeStyleboxOverride("normal", rest);
                button.AddThemeStyleboxOverride("hover", lit);
                button.AddThemeStyleboxOverride("pressed", lit);
            }
            name.Pressed += () =>
            {
                // The table chosen already (other than the turn's): back to following the turn.
                _viewed = seat == shown && _viewed is not null ? null : seat;
                Refresh();
            };
            row.AddChild(name);
            _playerList.AddChild(row);
        }
    }

    /// <summary>
    /// A career table on the compact board: its picture behind the whole screen, and under each table shown its seat's
    /// playmat (as wide as at the table, as tall as the rows of cards it holds); a big tournament's mat under both.
    /// </summary>
    private void LayoutCompactTable(string json)
    {
        var shared = _match!.TournamentMat;
        var span = new Rect2();
        int shown = 0;
        float line = 0;
        foreach (var mat in _tableMats) mat.Visible = false;
        for (int i = 0; i < _areas.Count; i++)
        {
            var area = _areas[i];
            area.FieldBand = null;
            area.OpenEdge = shared is not null;
            if (!area.Visible) continue;
            bool mine = area.Player == Bottom;
            var place = Arcanum.UI.Career.Hotspot.LoadArea(json, mine ? "matBottom" : "matTop", mine ? TableMatBottom : TableMatTop);
            // The rows' band, measured from the area's edge towards the middle of the table (its top, or its bottom when
            // it faces down), with the mat's margin around it.
            var (start, end) = area.DefaultFieldBand;
            float top = area.FacesDown ? area.Size.Y - end : start;
            var rect = new Rect2(place.Position.X * Size.X, area.Position.Y + top - MatMargin, place.Size.X * Size.X, end - start + 2 * MatMargin);
            var mat = _tableMats[mine ? 1 : 0];
            if (_match.TableMats?.ElementAtOrDefault(i) is { } id) mat.SetStyle(id);
            mat.Turned = !mine;
            mat.Visible = shared is null && _match.TableMats?.ElementAtOrDefault(i) is not null;
            mat.Position = rect.Position;
            mat.Size = rect.Size;
            span = shown++ > 0 ? span.Merge(rect) : rect;
            // The tournament's band lies between the two tables shown (at the top of this screen's strip), else along
            // the far edge of the one shown.
            if (mine) line = area.Position.Y;
        }
        bool any = shown > 0;
        if (shown == 1) line = span.Position.Y;
        _tournamentMat.Visible = shared is not null && any;
        if (shared is not null && any)
        {
            _tournamentMat.Position = span.Position;
            _tournamentMat.Size = span.Size;
            _tournamentMat.SetName(shared);
            _tournamentMat.SetLine(line - span.Position.Y);
        }
        _broadcast.Place(_phaseBar.AnchorTop * Size.Y, any ? span.End.X : Size.X * 0.765f);
    }

    private bool TargetsPlayer(TargetDecision t, PlayerId player) =>
        t.Request.CanAddMore(_chosenTargets.Count)
        && t.Request.LegalAt(_chosenTargets.Count).Any(o => o.Player == player && t.Request.IsAllowed(_chosenTargets.Count, o, _chosenTargets));
    /// <summary>The action panel's usual frame (the full board's).</summary>
    private StyleBox? _actionPanelBox;

    /// <summary>The compact board's frame: a thin line, so the panel's room goes to its text.</summary>
    private static readonly StyleBoxFlat CompactPanelBox = MakeCompactPanelBox();

    /// <summary>The top of the stack's card, drawn big in the compact board's large view of it.</summary>
    private readonly CardNode _actionCard = new()
    {
        SharpImage = true, ShowCounterBadge = false, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
    };

    /// <summary>
    /// The question whose panel (or large view) the player put away to look at the board; it shows as a small button under
    /// the step column until it's pressed or the question is answered (a card may be picked or played meanwhile).
    /// </summary>
    private Decision? _panelAwayFor;

    /// <summary>The panel put away: a small button that brings it back.</summary>
    private readonly Button _panelTab = BoardStyle.MakeButton("", 15, compact: true, plain: true);

    /// <summary>In the panel's corner: puts it away.</summary>
    private readonly Button _panelHide = BoardStyle.MakeButton("–", 16, compact: true, plain: true);

    private readonly Control _panelTabBox = new() { MouseFilter = MouseFilterEnum.Ignore };
    private string _panelTabText = "";

    private void BuildPanelTab()
    {
        _panelHide.Visible = false;
        _panelHide.CustomMinimumSize = new Vector2(30, 24);
        _panelHide.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _panelHide.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _panelHide.TooltipText = Loc.T("See table");
        _panelHide.AddThemeStyleboxOverride("normal", BoardStyle.Box(new Color(1, 1, 1, 0.06f), 8, Arcanum.UI.UiArt.Gold with { A = 0.6f }, 1));
        _panelHide.Pressed += () => { if (_session.CurrentDecision is { } decision) PutPanelAway(decision); };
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

    private void PutPanelAway(Decision decision)
    {
        _panelAwayFor = decision;
        Refresh();
    }

    private void BringPanelBack()
    {
        _panelAwayFor = null;
        Refresh();
    }

    private bool _panelAway;

    /// <summary>
    /// Whether the player put this question's panel away. A question inside the question (which ability to use, a second
    /// legendary permanent) shows its panel anyway.
    /// </summary>
    private bool IsPanelAway(Decision? decision)
    {
        if (!ReferenceEquals(_panelAwayFor, decision)) _panelAwayFor = null;
        return _compact && _panelAwayFor is not null && _abilityChoiceSource is null && _legendConfirm is null && _wardConfirm is null && _countAsk is null;
    }

    /// <summary>After the panel is built: the small button in its place, if it was put away.</summary>
    private void ShowPanelTab(GameView view, Decision? decision)
    {
        // With the card large beside it, the panel has its own "See table".
        _panelHide.Visible = _compact && !_actionCard.Visible;
        _panelTabBox.Visible = _panelAway;
        if (!_panelAway) return;
        _actionCard.Visible = false;
        _panelTabText = decision switch
        {
            PriorityDecision when view.Stack.Count > 0 => Loc.T("Respond"),
            PriorityDecision => Loc.T("Your\nmove"),
            ManaPaymentDecision => Loc.T("Pay"),
            TargetDecision => Loc.T("Target"),
            AttackDecision => Loc.T("Attack"),
            BlockDecision => Loc.T("Block"),
            ChooseCardsDecision => Loc.T("Cards"),
            _ => Loc.T("Answer"),
        };
        _panelTab.Text = _panelTabText;
        // Under the step column, where it covers no card.
        var size = new Vector2(_stepTrack.Size.X, 48);
        _panelTab.Size = size;
        _panelTabBox.Position = new Vector2(Size.X - 8 - size.X, Mathf.Min(StepTrackTop + _stepTrack.Size.Y + 8, Size.Y - 8 - size.Y));
        Arcanum.UI.PadFocus.Offer(_panelTabBox, _panelTab);
    }

    /// <summary>The time left to answer, in online games, on the panel put away too.</summary>
    private void ShowPanelTabTime(int left)
    {
        if (_panelTabBox.Visible) _panelTab.Text = left >= 0 ? $"{_panelTabText.Replace('\n', ' ')}\n{left / 60}:{left % 60:00}" : _panelTabText;
    }

    private static StyleBoxFlat MakeCompactPanelBox()
    {
        var box = BoardStyle.Box(new Color(0.06f, 0.06f, 0.07f, 0.95f), 8, Arcanum.UI.UiArt.Gold with { A = 0.55f }, 1);
        box.SetContentMarginAll(20);
        return box;
    }

    /// <summary>Shows <paramref name="card"/> big beside the action panel (placed by <see cref="PlaceActionPanel"/>).</summary>
    private CardView? _actionCardView;

    private void ShowActionCard(CardView card)
    {
        _actionCardView = card.FaceDownCard ?? card;
        _actionCard.Visible = true;
    }

    /// <summary>
    /// Places the action panel for the view in use. The full board keeps it at the right of the bottom half. The compact
    /// board stands it on the bottom edge left of the step column, so it grows upward and never leaves the screen, with a
    /// thin frame and bigger text. With a spell or ability on the stack it is half the screen wide (wider when its text
    /// needs it) and the top of the stack's card stands big at its left, always a gap away from it: when the card would
    /// get too small to read, the panel's text gets smaller first, then the card.
    /// </summary>
    private void PlaceActionPanel()
    {
        _actionPanel.AddThemeStyleboxOverride("panel", _compact ? CompactPanelBox : _actionPanelBox);
        _prompt.AddThemeFontSizeOverride("font_size", _compact ? 20 : 15);
        _stepLabel.AddThemeFontSizeOverride("font_size", _compact ? 24 : 20);
        // Kept for both boards' sizes (ScalePanelText starts from these).
        _prompt.SetMeta(PanelFontSize, _compact ? 20 : 15);
        _stepLabel.SetMeta(PanelFontSize, _compact ? 24 : 20);
        ScalePanelText(1);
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
        float right = -_stepTrack.Size.X - 16;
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
        if (_actionCardView is { } shown) _actionCard.Setup(shown, showCostPips: false); // after sizing: its sharp picture is made at this size
    }

    /// <summary>
    /// Gives the panel's wrapping labels the width they will have in a panel <paramref name="width"/> wide; with 0 they are
    /// left out while the panel's own width is measured (a wrapping label is as wide as it is given, so it would keep the
    /// width it had). Returns the panel's own width when it has wrapping labels, else 0.
    /// </summary>
    private float WrapPanelText(float width)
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
    private void FitButtons(float cap)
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
    private void FitPanelHeight()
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

    private int _panelFits;
    private bool _panelFitQueued;

    /// <summary>Space kept between the panel and the screen's top and bottom edges.</summary>
    private float PanelMargin => _compact ? 12 : 16;

    private void FitPanelHeightNow()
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
    private const string PanelFontSize = "panel_font_size";

    /// <summary>
    /// Sizes the action panel's text (labels and buttons) to <paramref name="scale"/> of the size it was made with
    /// (kept on each control the first time, so scaling again starts from it).
    /// </summary>
    private void ScalePanelText(float scale)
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
