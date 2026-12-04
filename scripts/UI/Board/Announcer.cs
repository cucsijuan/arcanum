// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Views;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// Shows what another player just did, one announcement at a time: a banner with the card involved, a sentence,
/// and arrows to whatever it affects. While announcements are queued the game waits (see the board's
/// presentation gate), so nothing an opponent does happens faster than the player can follow.
/// </summary>
public partial class Announcer : Control
{
    /// <param name="Turn">Show as the large "whose turn it is" banner (<see cref="Announcement.Text"/> is the title) instead of the card banner.</param>
    /// <param name="OnShown">Runs when this announcement starts being shown (e.g. a sound).</param>
    /// <param name="Group">Announcements of one group in a row (the same ability of the same card triggering again and again, the
    /// permanents a spell destroys) are said once: <paramref name="Merge"/> makes one announcement of the earlier one and the next.</param>
    /// <param name="Times">How many announcements this one stands for.</param>
    public sealed record Announcement(string Text, CardView? Card, double Seconds, Func<Control, IEnumerable<ArrowLayer.Arrow>>? Arrows = null,
        TurnInfo? Turn = null, Action? OnShown = null, string? Group = null, Func<Announcement, Announcement, Announcement>? Merge = null,
        int Times = 1, IReadOnlyList<string>? Items = null);

    /// <summary>What the turn banner shows under its title, and in which color.</summary>
    public sealed record TurnInfo(string Subtitle, Color Accent);

    private Queue<Announcement> _queue = new();
    private readonly TurnBanner _turnBanner = new();
    private readonly PanelContainer _banner = new();
    private readonly CardNode _card = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _text = BoardStyle.MakeTitle("", 22, BoardStyle.Text);
    private double _remaining;

    /// <summary>Arrows of the current announcement changed (from the banner card to its targets).</summary>
    public event Action<IReadOnlyList<ArrowLayer.Arrow>>? ArrowsChanged;

    /// <summary>An announcement starts being shown.</summary>
    public event Action? Shown;

    public bool Busy => _remaining > 0 || _queue.Count > 0;

    public Announcer()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        // Its banner is centered a little over a quarter of the way down the board (whatever its height).
        AnchorLeft = 0.5f; AnchorRight = 0.5f; AnchorTop = 0.27f; AnchorBottom = 0.27f;
        GrowHorizontal = GrowDirection.Both;
        GrowVertical = GrowDirection.Both;
        _banner.AddThemeStyleboxOverride("panel", BoardStyle.DialogBox(PanelKind.Board, new Color(0.05f, 0.05f, 0.07f, 0.94f), 12, BoardStyle.ActiveBorder, 2, padding: 14));
        _banner.MouseFilter = MouseFilterEnum.Ignore;
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 16);
        var holder = new Control { CustomMinimumSize = new Vector2(150, 209), MouseFilter = MouseFilterEnum.Ignore };
        _card.Size = new Vector2(150, 209);
        holder.AddChild(_card);
        row.AddChild(holder);
        _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.CustomMinimumSize = new Vector2(380, 0);
        _text.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(_text);
        _banner.AddChild(row);
        _banner.Visible = false;
        AddChild(_banner);
        _turnBanner.Position = new Vector2(0, 190); // a little above the middle of the screen
        AddChild(_turnBanner);
    }

    public void Enqueue(Announcement announcement)
    {
        if (announcement.Group is { } group && announcement.Merge is { } merge)
        {
            // The same thing again: added to the announcement still waiting, or to the one being shown (kept up a little longer).
            if (_queue.LastOrDefault() is { } waiting && waiting.Group == group)
            {
                _queue = new Queue<Announcement>(_queue.Take(_queue.Count - 1).Append(merge(waiting, announcement)));
                return;
            }
            if (_remaining > 0 && _current is { } shown && shown.Group == group)
            {
                _current = merge(shown, announcement);
                _text.Text = _current.Text;
                if (_current.Card is null) _card.GetParent<Control>().Visible = false;
                _banner.ResetSize();
                _banner.Position = -_banner.Size / 2;
                _remaining = Math.Max(_remaining, 0.8 * BoardStyle.AnimationScale);
                return;
            }
        }
        _queue.Enqueue(announcement);
        if (_remaining <= 0) ShowNext();
    }

    private Announcement? _current;

    public void Clear()
    {
        _queue.Clear();
        _current = null;
        _remaining = 0;
        _banner.Visible = false;
        _turnBanner.Stop();
        ArrowsChanged?.Invoke(Array.Empty<ArrowLayer.Arrow>());
    }

    public override void _Process(double delta)
    {
        if (_remaining <= 0) return;
        _remaining -= delta;
        if (_remaining <= 0) ShowNext();
    }

    private static readonly string ShotOn = OS.GetEnvironment("ARCANUM_SHOT_ON");

    private void ShowNext()
    {
        if (!_queue.TryDequeue(out var next))
        {
            _remaining = 0;
            _banner.Visible = false;
            _turnBanner.Stop();
            ArrowsChanged?.Invoke(Array.Empty<ArrowLayer.Arrow>());
            return;
        }
        _remaining = next.Seconds * BoardStyle.AnimationScale;
        _current = next;
        next.OnShown?.Invoke();
        Shown?.Invoke();
        // ARCANUM_SHOT_ON=<text> (with ARCANUM_SHOT=<file.png>): saves a picture of the board shortly after an announcement
        // containing that text appears, and quits (screenshots of announcements).
        if (ShotOn.Length > 0 && next.Text.Contains(ShotOn, StringComparison.OrdinalIgnoreCase) && OS.GetEnvironment("ARCANUM_SHOT") is { Length: > 0 } shot)
            GetTree().CreateTimer(0.6).Timeout += () =>
            {
                GetViewport().GetTexture().GetImage().SavePng(shot.Split(',')[0]);
                GetTree().Quit();
            };
        if (next.Turn is { } turn)
        {
            _banner.Visible = false;
            ArrowsChanged?.Invoke(Array.Empty<ArrowLayer.Arrow>());
            _turnBanner.Play(next.Text, turn.Subtitle, turn.Accent, _remaining);
            return;
        }
        _turnBanner.Stop();
        _text.Text = next.Text;
        _card.GetParent<Control>().Visible = next.Card is not null;
        if (next.Card is not null) _card.Setup(next.Card, showCostPips: false);
        _banner.Visible = true;
        _banner.ResetSize();
        _banner.Position = -_banner.Size / 2;
        ArrowsChanged?.Invoke(next.Arrows?.Invoke(next.Card is not null ? _card : _banner).ToList() ?? new List<ArrowLayer.Arrow>());
    }
}
