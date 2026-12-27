// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// A window with a group of cards laid out in rows (a pile opened, a hand looked at), over the board. Cards that can be
/// used right now are highlighted and act on click. The game says which cards, with what title and hint.
/// </summary>
public partial class CardsViewer : PanelContainer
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

    public CardsViewer()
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

    public virtual void Close()
    {
        Visible = false;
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

    /// <summary>The shown card with this id, if it's shown.</summary>
    public CardNode? FindCard(int id) =>
        Visible ? _grid.GetChildren().OfType<CardNode>().FirstOrDefault(n => !n.IsQueuedForDeletion() && n.Id == id) : null;

    /// <param name="usable">Cards that do something when clicked now (highlighted).</param>
    /// <param name="selected">Cards already chosen in the current choice.</param>
    /// <param name="closeText">The close button's text ("Back" while picking among several piles).</param>
    public void Show(string title, string hint, IReadOnlyList<CardFace> cards, Func<int, bool> usable, Func<int, bool> selected, string? closeText = null)
    {
        _close.Text = closeText ?? Loc.T("Close");
        _title.Text = title;
        _hint.Text = hint;

        foreach (var child in _grid.GetChildren()) child.QueueFree();
        foreach (var card in cards)
        {
            var node = new CardNode { CustomMinimumSize = CardSize, Size = CardSize };
            node.Setup(card, showCostPips: false);
            node.SetHighlight(selected(card.Id) ? CardHighlight.Selected : usable(card.Id) ? CardHighlight.Playable : CardHighlight.None);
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
