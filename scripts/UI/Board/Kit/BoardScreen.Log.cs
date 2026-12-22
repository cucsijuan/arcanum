// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.RegularExpressions;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// The game log, opened from the corner. Its card names are links: the card shows in the large preview, beside the log,
/// while the pointer is on its name. A touch on a name shows it until the next touch. With a controller, the log (once
/// open) is reached with the arrows like the table's cards; up and down then go from name to name, newest first, each one
/// showing its card.
/// </summary>
public abstract partial class BoardScreen
{
    protected readonly PanelContainer _logPanel = new();
    protected readonly RichTextLabel _log = new();
    protected readonly Label _logBadge = BoardStyle.MakeLabel("", 10, Colors.White);
    protected int _unreadLog;

    protected void BuildLog()
    {
        _logPanel.AnchorTop = 1; _logPanel.AnchorBottom = 1;
        _logPanel.OffsetLeft = 14; _logPanel.OffsetTop = -420; _logPanel.OffsetRight = 384; _logPanel.OffsetBottom = -64;
        _logPanel.AddThemeStyleboxOverride("panel", BoardStyle.DialogBox(PanelKind.Board, new Color(0.06f, 0.06f, 0.07f, 0.95f), 8, BoardStyle.PanelBorder, 1, artPadding: 8));
        _log.ScrollFollowing = true;
        _log.BbcodeEnabled = true;
        _log.AddThemeFontSizeOverride("normal_font_size", 13);
        _log.AddThemeColorOverride("default_color", BoardStyle.Text);
        _logPanel.AddChild(_log);
        SetUpLogLinks();
        _logPanel.Visible = false;
        _logPanel.ZIndex = BoardStyle.Z.Log;
        AddChild(_logPanel);
    }

    protected void ToggleLog()
    {
        _logPanel.Visible = !_logPanel.Visible;
        if (_logPanel.Visible) _unreadLog = 0;
        UpdateLogBadge();
    }

    protected void UpdateLogBadge()
    {
        _logBadge.Text = _unreadLog > 99 ? "99+" : _unreadLog.ToString();
        _logBadge.GetParent<Control>().Visible = _unreadLog > 0;
    }

    /// <summary>Adds a line to the log, counted in its badge while the log is closed.</summary>
    protected void Log(string line)
    {
        AppendLogLine(line);
        if (!_logPanel.Visible) _unreadLog++;
        UpdateLogBadge();
    }

    /// <summary>Each linked card as the line saw it (it may have left that zone or the game since), with its paragraph.</summary>
    protected readonly List<(CardFace Card, int Paragraph)> _logCards = new();

    /// <summary>The log's lines as written, links included (built again to mark the name a controller picked).</summary>
    protected readonly List<string> _logLines = new();

    protected int _logParagraphs;

    /// <summary>The link the controller picked, or -1.</summary>
    protected int _logPick = -1;

    /// <summary>The preview shows a card from the log (not one on the table).</summary>
    protected bool _previewFromLog;

    protected static readonly Color LogLinkColor = new(0.96f, 0.85f, 0.55f);

    protected void SetUpLogLinks()
    {
        _log.MetaUnderlined = true;
        _log.MetaHoverStarted += meta => { if (!_touch && LinkOf(meta) is { } i) ShowLogCard(i); };
        _log.MetaHoverEnded += _ => { if (!_touch && _logPick < 0) HideLogCard(); };
        // A touch (or a click) on a name: the card shows until the next touch (see PutPreviewAwayIfMissed).
        _log.MetaClicked += meta => { if (LinkOf(meta) is { } i) ShowLogCard(i); };
        // A controller reaches the open log like a card on the table; it then picks names with up and down.
        _log.FocusMode = Control.FocusModeEnum.All;
        Arcanum.UI.PadFocus.Reachable(_log);
        _log.FocusEntered += () => { if (Arcanum.UI.PadFocus.UsingButtons && _logCards.Count > 0) { PickLogLink(_logCards.Count - 1); ShowLogCard(_logCards.Count - 1); } };
        _log.FocusExited += () => { if (_logPick >= 0) { PickLogLink(-1); HideLogCard(); } };
        _logPanel.VisibilityChanged += () => { if (!_logPanel.Visible && _previewFromLog) { PickLogLink(-1); HideLogCard(); } };
    }

    /// <summary>A card's name in a log line, as a link .</summary>
    protected string LogLink(CardFace card, string name)
    {
        _logCards.Add((card, _logParagraphs));
        return $"[url={_logCards.Count - 1}][color=#{LogLinkColor.ToHtml(false)}]{name.Replace("[", "[lb]")}[/color][/url]";
    }

    protected void AppendLogLine(string line)
    {
        // The links were made before the line knew where it goes: a line opening a turn starts with a blank paragraph.
        if (line.StartsWith('\n'))
            for (int i = _logCards.Count - 1; i >= 0 && _logCards[i].Paragraph == _logParagraphs; i--)
                _logCards[i] = (_logCards[i].Card, _logParagraphs + 1);
        _logLines.Add(line);
        _log.AppendText(line + "\n");
        _logParagraphs += line.Count(c => c == '\n') + 1;
    }

    protected void ClearLog()
    {
        _log.Clear();
        _logLines.Clear();
        _logCards.Clear();
        _logParagraphs = 0;
        _logPick = -1;
    }

    protected int? LinkOf(Variant meta) => int.TryParse(meta.AsString(), out var i) && i >= 0 && i < _logCards.Count ? i : null;

    /// <summary>The preview beside the log panel, so it covers none of its lines.</summary>
    protected void ShowLogCard(int link)
    {
        var at = new Vector2(_logPanel.Position.X + _logPanel.Size.X + 12,
            Mathf.Clamp(_logPanel.Position.Y + _logPanel.Size.Y - BoardStyle.PreviewSize.Y, 8, Mathf.Max(8, Size.Y - BoardStyle.PreviewSize.Y - 8)));
        ShowPreview(_logCards[link].Card, null, at);
        _previewFromLog = true;
    }

    protected void HideLogCard()
    {
        if (!_previewFromLog) return;
        _previewFromLog = false;
        _touchPick = null;
        HidePreview(_preview);
    }

    /// <summary>Up and down on the focused log go from name to name (newest at the bottom); left and right leave it.</summary>
    protected bool LogTakesArrow(InputEvent @event)
    {
        if (!_log.HasFocus() || _logCards.Count == 0) return false;
        int step = @event.IsActionPressed("ui_up") ? -1 : @event.IsActionPressed("ui_down") ? 1 : 0;
        if (step == 0) return false;
        int next = Mathf.Clamp((_logPick < 0 ? _logCards.Count : _logPick) + step, 0, _logCards.Count - 1);
        PickLogLink(next);
        ShowLogCard(next);
        return true;
    }

    /// <summary>Marks the picked name (the log is written again with it highlighted) and scrolls to its line.</summary>
    protected void PickLogLink(int link)
    {
        if (link == _logPick) return;
        _logPick = link;
        _log.Clear();
        var mark = link < 0 ? null : new Regex($@"\[url={link}\](.*?)\[/url\]");
        foreach (var line in _logLines)
            _log.AppendText((mark?.Replace(line, m => $"[url={link}][bgcolor=#5a4a1c]{m.Groups[1].Value}[/bgcolor][/url]") ?? line) + "\n");
        if (link >= 0) _log.ScrollToParagraph(Math.Max(0, _logCards[link].Paragraph - 2));
    }
}
