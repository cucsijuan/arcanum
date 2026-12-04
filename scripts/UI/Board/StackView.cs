// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Views;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// Spells waiting to resolve, cascaded with the top of the stack in front. The same ability of the same card with the same
/// targets, several times in a row (a trigger for each creature that died), shows once with a "×N" tag; anything else between
/// them keeps them apart. Taller than a share of the screen, the stack scrolls, kept at its top (the next to resolve).
/// </summary>
public partial class StackView : Control
{
    private const float Cascade = 34;

    /// <summary>The most of the screen's height the stack takes before it scrolls.</summary>
    private const float MaxScreenShare = 0.4f;

    private static readonly float RowWidth = BoardStyle.BattlefieldCardSize.X + 176;

    private readonly Label _title = BoardStyle.MakeLabel("Stack", 13);
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, MouseFilter = MouseFilterEnum.Pass };
    private readonly Control _content = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<CardNode> _cards = new();
    private readonly List<Label> _labels = new();
    private readonly List<Label> _counts = new();

    /// <summary>Each shown row: the first and last stack index it stands for (0 = bottom).</summary>
    private readonly List<(int First, int Last)> _rows = new();

    public event Action<CardNode>? CardHoverStarted;
    public event Action<CardNode>? CardHoverEnded;

    /// <summary>A stack item was clicked (index 0 = bottom), e.g. to target it.</summary>
    public event Action<int>? ItemClicked;

    public StackView()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _title.Position = new Vector2(0, -22);
        AddChild(_title);
        _scroll.AddChild(_content);
        AddChild(_scroll);
    }

    /// <summary>Card node showing the i-th stack item (0 = bottom), for arrows to its targets: its row's, when grouped.</summary>
    public CardNode? NodeAt(int index)
    {
        int row = _rows.FindIndex(r => index >= r.First && index <= r.Last);
        return row >= 0 && row < _cards.Count && _cards[row].Visible ? _cards[row] : null;
    }

    /// <summary>The same ability of the same card, with the same targets: shown as one row.</summary>
    private static bool Same(StackItemView a, StackItemView b) =>
        a.AbilityText is not null && a.AbilityText == b.AbilityText && a.Card.Id == b.Card.Id && a.Controller == b.Controller
        && a.Targets.SequenceEqual(b.Targets);

    public void Refresh(IReadOnlyList<StackItemView> stack)
    {
        Visible = stack.Count > 0;
        _title.Text = $"Stack ({stack.Count})";
        _rows.Clear();
        for (int i = 0; i < stack.Count; i++)
        {
            if (_rows.Count > 0 && Same(stack[_rows[^1].Last], stack[i])) _rows[^1] = (_rows[^1].First, i);
            else _rows.Add((i, i));
        }
        while (_cards.Count < _rows.Count)
        {
            var node = new CardNode { Size = BoardStyle.BattlefieldCardSize };
            node.HoverStarted += c => CardHoverStarted?.Invoke(c);
            node.HoverEnded += c => CardHoverEnded?.Invoke(c);
            int row = _cards.Count;
            // A grouped row stands for identical items: a click means the one nearest the top.
            node.Clicked += _ => { if (row < _rows.Count) ItemClicked?.Invoke(_rows[row].Last); };
            _content.AddChild(node);
            _cards.Add(node);
            var label = BoardStyle.MakeLabel("", 11, BoardStyle.Text);
            label.AddThemeConstantOverride("outline_size", 6);
            label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.AddThemeConstantOverride("line_spacing", -4);
            label.Size = new Vector2(RowWidth - BoardStyle.BattlefieldCardSize.X - 6, 0);
            _content.AddChild(label);
            _labels.Add(label);
            var count = BoardStyle.MakeLabel("", 15, new Color("f2c14e"), bold: true);
            count.AddThemeConstantOverride("outline_size", 7);
            count.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.95f));
            count.MouseFilter = MouseFilterEnum.Ignore;
            _content.AddChild(count);
            _counts.Add(count);
        }
        int child = 0;
        for (int r = 0; r < _cards.Count; r++)
        {
            bool used = r < _rows.Count;
            _cards[r].Visible = used;
            if (!used)
            {
                _labels[r].Visible = _counts[r].Visible = false;
                continue;
            }
            var (first, last) = _rows[r];
            var item = stack[last];
            bool top = r == _rows.Count - 1;
            // Drawn in order, so each row covers the one before it and the top of the stack is in front.
            _content.MoveChild(_cards[r], child++);
            _content.MoveChild(_labels[r], child++);
            _content.MoveChild(_counts[r], child++);
            _cards[r].Setup(item.Card, showCostPips: false);
            _cards[r].Position = new Vector2(0, r * Cascade);
            // Abilities show their text next to the source card, so they read differently from spells; under another row,
            // only its first line, which fits above the next one.
            _labels[r].Visible = item.AbilityText is not null;
            _labels[r].Text = item.AbilityText ?? "";
            _labels[r].MaxLinesVisible = top ? -1 : 1;
            _labels[r].Position = new Vector2(BoardStyle.BattlefieldCardSize.X + 6, r * Cascade + 2);
            _counts[r].Visible = last > first;
            _counts[r].Text = $"×{last - first + 1}";
            _counts[r].ResetSize();
            _counts[r].Position = new Vector2(BoardStyle.BattlefieldCardSize.X - _counts[r].Size.X - 4, r * Cascade + 2);
        }
        float height = _rows.Count == 0 ? 0 : (_rows.Count - 1) * Cascade + BoardStyle.BattlefieldCardSize.Y + 40;
        _content.CustomMinimumSize = new Vector2(RowWidth, height);
        // A share of the screen, and never past its bottom edge.
        float screen = GetViewportRect().Size.Y;
        float most = Mathf.Max(BoardStyle.BattlefieldCardSize.Y + Cascade * 2, Mathf.Min(screen * MaxScreenShare, screen - GlobalPosition.Y - 16));
        _scroll.Size = new Vector2(RowWidth + 14, Mathf.Min(height, most));
        // Kept at the top of the stack, the next to resolve.
        Callable.From(() => { if (IsInstanceValid(_scroll)) _scroll.ScrollVertical = (int)_scroll.GetVScrollBar().MaxValue; }).CallDeferred();
    }
}
