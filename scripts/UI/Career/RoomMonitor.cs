// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI.Career;

/// <summary>What the room's computer shows: the browser on the mailbox, with the career's own mails.</summary>
/// <param name="Mailbox">The mail service's name.</param>
/// <param name="Tabs">The browser's tabs, the mailbox first: a site's mark and its short name.</param>
/// <param name="Mails">The newest mails: who sent it, its subject and whether it's unread.</param>
/// <param name="Unread">All the unread mails, also those that don't fit.</param>
/// <param name="Time">The task bar's clock.</param>
public sealed record MonitorDesktop(string Mailbox, IReadOnlyList<(MonitorSite Site, string Name)> Tabs,
    IReadOnlyList<(string From, string Subject, bool Unread)> Mails, int Unread, string Time)
{
    /// <summary>Whether it would be drawn the same.</summary>
    public bool Same(MonitorDesktop? other) => other is not null && Mailbox == other.Mailbox && Unread == other.Unread && Time == other.Time
        && Tabs.SequenceEqual(other.Tabs) && Mails.SequenceEqual(other.Mails);
}

/// <summary>A site with a mark of its own on the browser's tabs.</summary>
public enum MonitorSite { Mail, Store, Mart, Drops }

/// <summary>
/// The screen of the room's computer: an old system's desktop, drawn in <see cref="Cells"/> big pixels (as many as the
/// room's picture has there) and shown behind a tube's glass (room_monitor.gdshader). It is drawn again only when what it
/// shows changes.
/// </summary>
public partial class RoomMonitor : TextureRect
{
    /// <summary>The desktop's size, in its own pixels.</summary>
    public static readonly Vector2I Cells = new(174, 134);

    /// <summary>The glass of the monitor in the room's picture (fractions), when the picture's file doesn't say ("screen").</summary>
    public static readonly Rect2 Area = new(1116f / 2752, 489f / 1536, 522f / 2752, 402f / 1536);

    private readonly SubViewport _viewport = new() { Size = Cells, Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
    private readonly Desktop _desktop = new();

    public RoomMonitor()
    {
        ExpandMode = ExpandModeEnum.IgnoreSize;
        StretchMode = StretchModeEnum.Scale;
        TextureFilter = TextureFilterEnum.Linear;
        if (ResourceLoader.Exists("res://shaders/room_monitor.gdshader"))
            Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/room_monitor.gdshader") };
        _viewport.AddChild(_desktop);
        AddChild(_viewport);
        Texture = _viewport.GetTexture();
    }

    public void Show(MonitorDesktop desktop)
    {
        if (desktop.Same(_desktop.Shown)) return;
        _desktop.Shown = desktop;
        _desktop.QueueRedraw();
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    /// <summary>The desktop itself: wallpaper, icons, the browser's window, the task bar and the pointer.</summary>
    private sealed partial class Desktop : Control
    {
        public MonitorDesktop? Shown;

        private const int TextSize = 8;
        private static readonly Color Navy = new("24386a"), Grey = new("c8c2b2"), Light = new("f1ece0"), Dark = new("6d6758"), Ink = new("1d2233"),
            White = new("fffdf6"), Page = new("f4f1e8"), Tab = new("b3ac9b"), Blue = new("2f63b8"), Gold = new("e2b458"), Red = new("c8453a"),
            Green = new("3f8f5a"), Brown = new("7a4a2c"), Purple = new("5b3a8c"), Black = new("16131c"), Mid = new("8d8775");

        private Font? _font;

        public Desktop()
        {
            Size = Cells;
            TextureFilter = TextureFilterEnum.Nearest;
        }

        public override void _Draw()
        {
            if (Shown is not { } desktop) return;
            _font ??= ResourceLoader.Exists("res://fonts/tiny5/Tiny5-Regular.ttf") ? GD.Load<Font>("res://fonts/tiny5/Tiny5-Regular.ttf") : ThemeDB.FallbackFont;
            Wallpaper();
            Icon(4, Computer, Loc.T("My PC"));
            Icon(28, Envelope, Loc.T("Mail"));
            Icon(50, Globe, Loc.T("Web"), land: true);
            Icon(74, Deck, Loc.T("Decks"));
            Icon(98, Bin, Loc.T("Trash"));
            Browser(desktop);
            TaskBar(desktop);
            Marks(118, 97, Pointer);
        }

        // ------------------------------------------------------------ the parts

        /// <summary>A dithered blue-green gradient in a few steps, as an old palette would have it.</summary>
        private void Wallpaper()
        {
            ReadOnlySpan<int> bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
            Color top = new("265c7a"), bottom = new("428492");
            for (int y = 0; y < Cells.Y; y++)
            {
                float step = y / (float)Cells.Y * 4;
                int whole = (int)step;
                Fill(0, y, Cells.X, 1, top.Lerp(bottom, whole / 4f));
                for (int x = 0; x < Cells.X; x++)
                    if ((step - whole) * 16 > bayer[y % 4 * 4 + x % 4]) Fill(x, y, 1, 1, top.Lerp(bottom, (whole + 1) / 4f));
            }
        }

        private void Icon(int y, string[] rows, string name, bool land = false)
        {
            Marks(11, y, rows, land);
            name = Fit(name, 34);
            int x = Math.Max(1, 18 - Width(name) / 2);
            Write(x + 1, y + 15, name, Black);
            Write(x, y + 14, name, White);
        }

        private void Browser(MonitorDesktop desktop)
        {
            const int x = 36, y = 6, w = 135, h = 110;
            Fill(x + 2, y + 2, w, h, new Color("1c4a5e"));
            Bevel(x, y, w, h, Grey);
            Fill(x + 2, y + 2, w - 4, 9, Navy);
            Write(x + 4, y + 4, Fit($"{desktop.Mailbox} - {Loc.C("computer", "Inbox")}", w - 36), White);
            for (int i = 0; i < 3; i++) Bevel(x + w - 29 + i * 9, y + 3, 8, 7, Grey);
            Fill(x + w - 27, y + 7, 4, 1, Ink); // minimize, maximize, close
            Frame(x + w - 18, y + 5, 4, 3, Ink);
            Marks(x + w - 9, y + 5, ["i..i", ".ii.", "i..i"]);

            // The tabs: every site's name while they fit, then only its mark, the last ones first.
            const int room = w - 4;
            int Tabbed(int named) => desktop.Tabs.Select((t, i) => 11 + (i < named ? Width(t.Name) : 0)).Sum();
            int names = desktop.Tabs.Count;
            while (names > 1 && Tabbed(names) > room) names--;
            int at = x + 2;
            for (int i = 0; i < desktop.Tabs.Count; i++)
            {
                var (site, name) = desktop.Tabs[i];
                int width = 11 + (i < names ? Width(name) : 0), low = i == 0 ? 0 : 1;
                Fill(at, y + 13 + low, width, 11 - low, i == 0 ? Page : Tab);
                Fill(at, y + 13 + low, width, 1, Light);
                Fill(at, y + 14, 1, 9, Light);
                Fill(at + width - 1, y + 14, 1, 9, Dark);
                Marks(at + 2, y + 15, Mark(site));
                if (i < names) Write(at + 10, y + 16, name, i == 0 ? Ink : Dark);
                at += width;
            }

            const int page = y + 23;
            Fill(x + 2, page, w - 4, h - 25, Page);
            Fill(x + 4, page + 2, w - 8, 10, White);
            Frame(x + 4, page + 2, w - 8, 10, Mid);
            Write(x + 7, page + 4, Fit($"www.{desktop.Mailbox.ToLowerInvariant().Replace(' ', '-')}.com", w - 14), Dark);
            Marks(x + 5, page + 14, Mark(MonitorSite.Mail));
            var inbox = Loc.C("computer", "Inbox");
            Write(x + 15, page + 15, inbox, Navy);
            if (desktop.Unread > 0) Write(x + 21 + Width(inbox), page + 15, Loc.T($"{desktop.Unread} new"), Red);
            Fill(x + 4, page + 22, w - 8, 1, Tab);
            for (int i = 0; i < Math.Min(5, desktop.Mails.Count); i++)
            {
                var (from, subject, unread) = desktop.Mails[i];
                int row = page + 25 + i * 11;
                Fill(x + 4, row, w - 8, 10, unread ? White : Page);
                Fill(x + 4, row + 9, w - 8, 1, Tab);
                if (unread) Fill(x + 7, row + 3, 3, 3, Blue);
                Write(x + 13, row + 2, Fit(from, 27), unread ? Ink : Dark);
                Write(x + 42, row + 2, Fit(subject, w - 54), unread ? Ink : Dark);
            }

            // The scroll bar, for show.
            const int bar = x + w - 10;
            Bevel(bar, page + 12, 8, h - 37, Tab, raised: false);
            Bevel(bar, page + 12, 8, 8, Grey);
            Bevel(bar, page + 22, 8, 18, Grey);
            Bevel(bar, y + h - 10, 8, 8, Grey);
            Marks(bar + 2, page + 15, [".ii.", "iiii"]);
            Marks(bar + 2, y + h - 7, ["iiii", ".ii."]);
        }

        private void TaskBar(MonitorDesktop desktop)
        {
            int y = Cells.Y - 13;
            Fill(0, y, Cells.X, 13, Grey);
            Fill(0, y, Cells.X, 1, Light);
            var start = Fit(Loc.C("task bar", "Start"), 34);
            int x = 2, width = Width(start) + 14;
            Bevel(x, y + 2, width, 10, Grey);
            Marks(x + 2, y + 3, Star);
            Write(x + 11, y + 4, start, Ink);
            x += width + 2;
            Fill(x, y + 3, 1, 8, Dark);
            Fill(x + 1, y + 3, 1, 8, Light);
            x += 4;

            // The clock on the right, with an envelope while there is mail to read.
            int clock = Width(desktop.Time) + 6 + (desktop.Unread > 0 ? 10 : 0), tray = Cells.X - 2 - clock;
            Bevel(tray, y + 2, clock, 10, Grey, raised: false);
            if (desktop.Unread > 0) Marks(tray + 3, y + 4, ["wwwwwww", "wnwwwnw", "wwnwnww", "wwwnwww", "wwwwwww"]);
            Write(tray + clock - 2 - Width(desktop.Time), y + 4, desktop.Time, Ink);

            var name = Fit(desktop.Mailbox, tray - x - 16);
            Bevel(x, y + 2, Width(name) + 14, 10, Light, raised: false);
            Marks(x + 2, y + 3, Mark(MonitorSite.Mail));
            Write(x + 12, y + 4, name, Ink);
        }

        // ------------------------------------------------------------ drawing

        private void Fill(int x, int y, int w, int h, Color color) => DrawRect(new Rect2(x, y, w, h), color);

        private void Frame(int x, int y, int w, int h, Color color)
        {
            Fill(x, y, w, 1, color);
            Fill(x, y + h - 1, w, 1, color);
            Fill(x, y, 1, h, color);
            Fill(x + w - 1, y, 1, h, color);
        }

        private void Bevel(int x, int y, int w, int h, Color face, bool raised = true)
        {
            Fill(x, y, w, h, face);
            Fill(x, y, w, 1, raised ? Light : Dark);
            Fill(x, y, 1, h, raised ? Light : Dark);
            Fill(x, y + h - 1, w, 1, raised ? Dark : Light);
            Fill(x + w - 1, y, 1, h, raised ? Dark : Light);
        }

        /// <summary>Text whose capitals are five pixels tall, with their top at <paramref name="y"/>.</summary>
        private void Write(int x, int y, string text, Color color) =>
            DrawString(_font!, new Vector2(x, y + 5), text, fontSize: TextSize, modulate: color);

        private int Width(string text) => (int)MathF.Ceiling(_font!.GetStringSize(text, fontSize: TextSize).X);

        /// <summary>The text, cut with dots when it's wider than <paramref name="width"/>.</summary>
        private string Fit(string text, int width)
        {
            if (Width(text) <= width) return text;
            while (text.Length > 1 && Width(text + "…") > width) text = text[..^1].TrimEnd();
            return text + "…";
        }

        /// <summary>A small picture, a letter a pixel: the letters of <see cref="ColorOf"/>, anything else is see-through.</summary>
        private void Marks(int x, int y, string[] rows, bool land = false)
        {
            for (int j = 0; j < rows.Length; j++)
                for (int i = 0; i < rows[j].Length; i++)
                    if (ColorOf(land && rows[j][i] == 'g' ? 'e' : rows[j][i]) is { } color) Fill(x + i, y + j, 1, 1, color);
        }

        private static Color? ColorOf(char letter) => letter switch
        {
            'k' => Black, 'g' => Grey, 'b' => Blue, 'w' => White, 'e' => Green, 'd' => Mid, 'p' => Purple, 'y' => Gold,
            'n' => Navy, 'r' => Red, 'o' => Brown, 'i' => Ink, _ => null,
        };

        private static string[] Mark(MonitorSite site) => site switch
        {
            MonitorSite.Store => ["rwrwrwr", "rwrwrwr", "ooooooo", "owwoyyo", "owwoyyo", "ooooyyo", "ooooyyo"],
            MonitorSite.Mart => [".bbbbb.", "bbwwwbb", "bwwbbbb", "bwbbbbb", "bwwbbwb", "bbwwwbb", ".bbbbb."],
            MonitorSite.Drops => [".kkkkk.", "kkyyykk", "kykkkyk", "kykkkyk", "kykkkyk", "kykkkyk", "kkkkkkk"],
            _ => ["nnnnnnn", "nwwwwwn", "nnwwwnn", "nwnwnwn", "nwwnwwn", "nwwwwwn", "nnnnnnn"],
        };

        private static readonly string[] Computer =
        [
            "kkkkkkkkkkkk..", "kggggggggggk..", "kgkkkkkkkkgk..", "kgkbbbbbbkgk..", "kgkbwbbbbkgk..", "kgkbbbbbbkgk..", "kgkkkkkkkkgk..",
            "kggggggggegk..", "kkkkkkkkkkkk..", "...kggggk.....", "kkkkkkkkkkkkk.", "kgdgdgdgdggdk.", "kkkkkkkkkkkkk.",
        ];

        private static readonly string[] Envelope =
        [
            "kkkkkkkkkkkkkk", "kwwwwwwwwwwwwk", "kkwwwwwwwwwwkk", "kwkwwwwwwwwkwk", "kwwkwwwwwwkwwk", "kwwwkwwwwkwwwk", "kwwwwkkkkwwwwk",
            "kwwwkwwwwkwwwk", "kwkkwwwwwwkkwk", "kkkkkkkkkkkkkk",
        ];

        private static readonly string[] Globe =
        [
            "....kkkkkk....", "..kkbbggbbkk..", ".kbbgggggbbbk.", ".kbggggggbbbk.", "kbbbgggggbbbbk", "kbbbbggbbbggbk", "kbbbbbbbbgggbk",
            "kbbggbbbbgggbk", "kbbgggbbbbggbk", ".kbggggbbbbbk.", ".kbbgggbbbbbk.", "..kkbbbbbbkk..", "....kkkkkk....",
        ];

        private static readonly string[] Deck =
        [
            "...kkkkkkkkk..", "..kpppppppppk.", ".kkkkkkkkkppk.", "kpppppppppkpk.", "kpppppppppkpk.", "kppppyppppkpk.", "kpppyyypppkpk.",
            "kppyyyyyppkpk.", "kpppyyypppkpk.", "kppppyppppkpk.", "kpppppppppkkk.", "kpppppppppk...", "kkkkkkkkkkk...",
        ];

        private static readonly string[] Bin =
        [
            "....kkkkkk....", "..kkddddddkk..", ".kddddddddddk.", ".kkkkkkkkkkkk.", "..kgggggggdk..", "..kgdgdgdgdk..", "..kgdgdgdgdk..",
            "..kgdgdgdgdk..", "..kgdgdgdgdk..", "..kgdgdgdgdk..", "..kgggggggdk..", "...kkkkkkkk...",
        ];

        private static readonly string[] Star = ["...p...", "...p...", "..ppp..", "ppppppp", "..ppp..", "...p...", "...p..."];

        private static readonly string[] Pointer =
        [
            "k.......", "kk......", "kwk.....", "kwwk....", "kwwwk...", "kwwwwk..", "kwwwwwk.", "kwwwwwwk", "kwwwkkkk", "kwkwwk..", "kk.kwwk.", "k...kk..",
        ];
    }
}
