// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// Every card in one player's graveyard or exile, opened by clicking that pile. Cards that can be used right now
/// (cast from exile after an Adventure, flashback, graveyard abilities, targets) are highlighted and act on click.
/// Also shows the tokens of one stack on the battlefield one by one, to pick which of them to target, and another
/// player's hand while the compact board keeps it out of sight.
/// </summary>
public partial class ZoneViewer : PanelContainer
{
    private static readonly Vector2 CardSize = BoardStyle.HandCardSize * 1.25f;

    private readonly Label _title = BoardStyle.MakeTitle("", 18, BoardStyle.Text);
    private readonly Label _hint = BoardStyle.MakeLabel("", 13, BoardStyle.TextDim);
    private readonly HFlowContainer _grid = new();
    private readonly HBoxContainer _header = new();
    private readonly Button _close = BoardStyle.MakeButton(Loc.T("Close"), 14);

    public event Action<CardNode>? CardClicked;
    public event Action<CardNode>? CardHoverStarted;
    public event Action<CardNode>? CardHoverEnded;

    /// <summary>Whose zone is shown, and which one.</summary>
    public PlayerId Player { get; private set; }
    public Zone Zone { get; private set; }

    /// <summary>The tokens of a battlefield stack being shown instead of a zone; null when showing a zone.</summary>
    public IReadOnlyList<CardId>? Pile { get; private set; }

    public ZoneViewer()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        ZIndex = BoardStyle.Z.ActionPanel - 5;
        AddThemeStyleboxOverride("panel", BoardStyle.DialogBox(PanelKind.Board, new Color(0.06f, 0.06f, 0.07f, 0.97f), 10, BoardStyle.PanelBorder, 1, artPadding: 10));

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        AddChild(box);

        _header.AddThemeConstantOverride("separation", 12);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _header.AddChild(_title);
        _close.Pressed += Close;
        _header.AddChild(_close);
        box.AddChild(_header);
        box.AddChild(_hint);

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        _grid.AddThemeConstantOverride("h_separation", 8);
        _grid.AddThemeConstantOverride("v_separation", 8);
        _grid.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_grid);
        box.AddChild(scroll);
    }

    public void Open(PlayerId player, Zone zone)
    {
        Player = player;
        Zone = zone;
        Pile = null;
        Visible = true;
    }

    /// <summary>Shows each token of one stack on the battlefield, so one of them can be picked.</summary>
    public void OpenPile(PlayerId controller, IReadOnlyList<CardId> tokens)
    {
        Player = controller;
        Zone = Zone.Battlefield;
        Pile = tokens;
        Visible = true;
    }

    public void Close()
    {
        Visible = false;
        Pile = null;
        foreach (var child in _grid.GetChildren()) child.QueueFree();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (Visible && @event is InputEventKey { Pressed: true, Keycode: Key.Escape })
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    /// <param name="usable">Cards that do something when clicked now (highlighted).</param>
    /// <param name="selected">Cards already chosen in the current choice.</param>
    /// <param name="closeText">The close button's text ("Back" while picking among several piles).</param>
    /// <summary>The shown card with this id, if it's shown.</summary>
    public CardNode? FindCard(CardId id) =>
        Visible ? _grid.GetChildren().OfType<CardNode>().FirstOrDefault(n => !n.IsQueuedForDeletion() && n.Id == id) : null;

    public void Refresh(GameView view, Func<CardId, bool> usable, Func<CardId, bool> selected, string? closeText = null)
    {
        if (!Visible) return;
        _close.Text = closeText ?? Loc.T("Close");
        var owner = view.Players[Player.Value];
        List<CardView> cards;
        if (Pile is { } pile)
        {
            cards = pile.Select(view.FindCard).OfType<CardView>().Where(c => c.Zone == Zone.Battlefield).ToList();
            if (cards.Count == 0) { Close(); return; } // the tokens are gone
            _title.Text = Loc.T($"{cards[0].Name} tokens of {owner.Name} ({cards.Count})");
            _hint.Text = Loc.T("Click the token to target.");
        }
        else if (Zone == Zone.Hand)
        {
            // Another player's hand: face down, but for the cards revealed to this screen.
            cards = owner.Hand.ToList();
            _title.Text = Loc.T($"Hand of {owner.Name} ({cards.Count})");
            int usableNow = cards.Count(c => usable(c.Id));
            _hint.Text = cards.Count == 0 ? Loc.T("Empty.")
                : usableNow > 0 ? Loc.T($"Highlighted cards can be chosen now ({usableNow}): click one.")
                : cards.All(c => c.IsHidden) ? Loc.T("Its cards are hidden.") : Loc.T("Hover a revealed card to see it large.");
        }
        else
        {
            cards = (Zone == Zone.Graveyard ? owner.Graveyard : owner.Exile).Reverse().ToList(); // most recent first
            _title.Text = Zone == Zone.Graveyard ? Loc.T($"Graveyard of {owner.Name} ({cards.Count})") : Loc.T($"Exile of {owner.Name} ({cards.Count})");
            int playable = cards.Count(c => usable(c.Id));
            _hint.Text = cards.Count == 0 ? Loc.T("Empty.")
                : playable > 0 ? Loc.T($"Highlighted cards can be used now ({playable}): click one.")
                : Loc.T("Most recent first. Hover a card to see it large.");
        }

        foreach (var child in _grid.GetChildren()) child.QueueFree();
        foreach (var view1 in cards)
        {
            var node = new CardNode { CustomMinimumSize = CardSize, Size = CardSize };
            node.Setup(view1, showCostPips: false);
            node.SetHighlight(selected(view1.Id) ? CardHighlight.Selected : usable(view1.Id) ? CardHighlight.Playable : CardHighlight.None);
            Arcanum.UI.PadFocus.Reachable(node); // a controller's arrows reach the cards to pick
            node.Clicked += n => CardClicked?.Invoke(n);
            node.HoverStarted += n => CardHoverStarted?.Invoke(n);
            node.HoverEnded += n => CardHoverEnded?.Invoke(n);
            _grid.AddChild(node);
        }

        // Centered over the board, wide enough for seven cards per row, as tall as needed up to most of the screen.
        var parent = GetParentAreaSize();
        int perRow = Math.Clamp(cards.Count, 4, 7);
        // Around the cards: the panel's frame, the title row and hint above them, and the scroll bar beside them (all
        // as tall as they are drawn, which depends on the interface art).
        var frame = GetThemeStylebox("panel").GetMinimumSize();
        float above = _header.GetCombinedMinimumSize().Y + _hint.GetCombinedMinimumSize().Y + 2 * 8;
        const float ScrollBar = 20;
        float width = perRow * (CardSize.X + 8) + frame.X + ScrollBar;
        int rows = Math.Max(1, (int)Math.Ceiling(cards.Count / (double)perRow));
        float height = Math.Min(parent.Y * 0.75f, rows * (CardSize.Y + 8) + above + frame.Y);
        Size = new Vector2(width, height);
        Position = (parent - Size) / 2;
    }
}
