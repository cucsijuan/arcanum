// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.RegularExpressions;
using Arcanum.Client;
using Arcanum.Data.Career;
using Arcanum.Data.Decks;
using Arcanum.UI.Board;
using Arcanum.UI.Menu;
using Godot;

namespace Arcanum.UI.Career;

/// <summary>
/// The player's mailbox, the computer's first tab: the store owner's welcome (with the link to choose the first deck),
/// the welcome gift, and the regulars' challenges for the day's daily matches (gone the next day). What was read is kept
/// on this device, not in the career.
/// </summary>
public partial class CareerScreen
{
    /// <summary>A mail: who sent it, its subject, the day it came and what it says (written into the page given).</summary>
    private sealed record Mail(string Id, string From, string Subject, DateOnly Day, Action<VBoxContainer> Body);

    private string? _mailOpen; // the mail shown, or null for the inbox

    /// <summary>Controls a guided tour can point at, by target ("tab:mail", "web:forum"...), as the page last built them.</summary>
    private readonly Dictionary<string, Control> _marks = new();

    /// <summary>The career the device's mail records belong to ("new" before one starts).</summary>
    private static string MailOwner => Career.HasCareer ? State.Seed.ToString() : "new";

    private static bool IsRead(string id) => Settings.Current.CareerMailRead.Contains($"{MailOwner}:{id}");

    private static void MarkRead(string id)
    {
        var key = $"{MailOwner}:{id}";
        if (Settings.Current.CareerMailRead.Contains(key)) return;
        // Another career's records and past days' challenges are dropped.
        var today = $"{MailOwner}:daily:{Today.DayNumber}:";
        Settings.Current.CareerMailRead = Settings.Current.CareerMailRead
            .Where(k => k.StartsWith(MailOwner + ":", StringComparison.Ordinal) && (!k.Contains(":daily:") || k.StartsWith(today, StringComparison.Ordinal)))
            .Append(key).ToArray();
        Settings.Save();
    }

    private int UnreadMail() => World is null ? 0 : Mails().Count(m => !IsRead(m.Id));

    /// <summary>A text of the module's career with its placeholders filled ({owner}, {store}, {cash}..., and the extra ones given).</summary>
    private static string Fill(string text, params (string Key, string Value)[] extra)
    {
        var c = World.Content;
        var values = new Dictionary<string, string>
        {
            ["owner"] = c.Mail.Owner, ["store"] = c.StoreName, ["forum"] = c.Forum.Name, ["mart"] = c.Mart.Name, ["player"] = Settings.PlayerName,
            ["cash"] = CareerRules.Money(c.Starter.Cash), ["boosters"] = c.Starter.Boosters.ToString(), ["featured"] = World.SetName(World.FeaturedSet(Today)),
            ["perDay"] = c.Dailies.PerDay.ToString(), ["win"] = CareerRules.Money(c.Dailies.Win), ["winBoosters"] = c.Dailies.WinBoosters.ToString(),
        };
        foreach (var (key, value) in extra) values[key] = value;
        return Regex.Replace(Loc.Content(text), @"\{(\w+)\}", m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
    }

    /// <summary>The mails, newest first: today's challenges, the welcome gift and the welcome.</summary>
    private List<Mail> Mails()
    {
        var mail = World.Content.Mail;
        var owner = $"{mail.Owner} ({World.Content.StoreName})";
        var list = new List<Mail>();
        if (Career.HasCareer)
        {
            var day = Today;
            int left = CareerRules.DailiesLeft(State, World, Career.Now);
            int played = World.Content.Dailies.PerDay - left;
            // A challenge kept with an older content version may name a deck it no longer has: it is left out.
            var received = ChallengesReceived(day).Where(r => World.HasDeck(r.Value.Deck)).ToDictionary(r => r.Key, r => r.Value);
            if (left > 0)
            {
                var (opponent, deck) = CareerRules.NextDailyOpponent(State, World, Career.Now);
                if (!received.ContainsKey(played)) KeepChallenge(day, played, opponent.Id, deck);
                list.Add(ChallengeMail(day, played, opponent, deck, current: true));
            }
            for (int k = played - 1; k >= 0; k--)
                if (received.TryGetValue(k, out var seen) && World.Content.Opponents.FirstOrDefault(o => o.Id == seen.Opponent) is { } opponent)
                    list.Add(ChallengeMail(day, k, opponent, seen.Deck, current: false));
            list.AddRange(DropMails());
            var started = CareerRules.DayOf(State.StartedUtc);
            var featured = ("featured", World.SetName(World.FeaturedSet(started)));
            list.Add(new Mail("gift", owner, Fill(mail.GiftSubject, featured), started, page =>
            {
                Paragraphs(page, mail.Gift, featured);
                var log = CareerStyle.LinkButton(Loc.T("Open \"My log\" >>"), false, 20);
                log.Pressed += () => { _site = Site.Store; _webPage = WebPage.Cards; ShowWebPage(); };
                page.AddChild(log);
            }));
        }
        list.Add(new Mail("welcome", owner, Fill(mail.WelcomeSubject), Career.HasCareer ? CareerRules.DayOf(State.StartedUtc) : Today, page =>
        {
            Paragraphs(page, mail.Welcome);
            if (Career.HasCareer)
            {
                // The owner's tour can be taken again at any time from the mail that started it.
                var tour = CareerStyle.Button(Loc.T("Show me around again  >>"), StartTour, 20);
                tour.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                page.AddChild(tour);
                return;
            }
            var choose = CareerStyle.Button(Fill(mail.WelcomeLink) + "  >>", () => { _site = Site.Store; ShowWebPage(); }, 22, primary: true);
            choose.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            page.AddChild(choose);
            PadFocus.Prefer(choose);
        }));
        return list;
    }

    private static void Paragraphs(VBoxContainer page, IEnumerable<string> paragraphs, params (string Key, string Value)[] extra)
    {
        foreach (var paragraph in paragraphs) page.AddChild(CareerStyle.Text(Fill(paragraph, extra), 20, CareerStyle.Ink, wrap: true));
    }

    /// <summary>A regular's challenge for a daily match of the day; the current one has the answer that plays it.</summary>
    private Mail ChallengeMail(DateOnly day, int match, OpponentSpec opponent, string deck, bool current)
    {
        var mail = World.Content.Mail;
        var random = CareerRandom.For(State.Seed, "mail", day.DayNumber, match);
        var subject = mail.ChallengeSubjects.Count == 0 ? opponent.Name : mail.ChallengeSubjects[random.Next(mail.ChallengeSubjects.Count)];
        var text = mail.Challenges.Count == 0 ? "" : mail.Challenges[random.Next(mail.Challenges.Count)];
        var extra = new[] { ("name", opponent.Name), ("style", opponent.Style), ("colors", DeckColors(CareerRules.OpponentDeck(State, World, opponent.Id, deck))) };
        return new Mail($"daily:{day.DayNumber}:{match}", opponent.Name, Fill(subject, extra), day, page =>
        {
            if (text.Length > 0) Paragraphs(page, new[] { text }, extra);
            if (current) ChallengeReply(page, opponent, deck);
            else page.AddChild(CareerStyle.Text(Loc.T("You played this match."), 20, CareerStyle.Good));
        });
    }

    /// <summary>The challenges received today on this device, by match: who sent them and the deck they play.</summary>
    private static Dictionary<int, (string Opponent, string Deck)> ChallengesReceived(DateOnly day)
    {
        var prefix = $"{MailOwner}:{day.DayNumber}:";
        var received = new Dictionary<int, (string, string)>();
        foreach (var record in Settings.Current.CareerChallenges)
            if (record.StartsWith(prefix, StringComparison.Ordinal) && record[prefix.Length..].Split(':', 3) is [var match, var opponent, var deck] && int.TryParse(match, out int k))
                received[k] = (opponent, deck);
        return received;
    }

    private static void KeepChallenge(DateOnly day, int match, string opponent, string deck)
    {
        var prefix = $"{MailOwner}:{day.DayNumber}:";
        Settings.Current.CareerChallenges = Settings.Current.CareerChallenges.Where(r => r.StartsWith(prefix, StringComparison.Ordinal))
            .Append($"{prefix}{match}:{opponent}:{deck}").ToArray();
        Settings.Save();
    }

    // ---------------------------------------------------------------- the mailbox's pages

    private void MailSite()
    {
        var page = WebPageBox(CareerStyle.Page, 18);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 4);
        page.AddChild(body);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 12);
        header.AddChild(new TextureRect { Texture = Icon(MailIconSvg, 40), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(40, 40) });
        var name = CareerStyle.Text(World.Content.Mail.Service, 32, CareerStyle.TitleBar);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(name);
        var who = CareerStyle.Text(Settings.PlayerName, 18, CareerStyle.InkDim);
        who.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(who);
        body.AddChild(header);
        body.AddChild(new HSeparator());

        var mails = Mails();
        if (_mailOpen is { } id && mails.FirstOrDefault(m => m.Id == id) is { } open)
        {
            MailMessage(body, open);
            return;
        }
        _mailOpen = null;
        Inbox(body, mails);
    }

    private void Inbox(VBoxContainer body, List<Mail> mails)
    {
        int unread = mails.Count(m => !IsRead(m.Id));
        body.AddChild(CareerStyle.Text(unread > 0 ? Loc.T($"Inbox  ·  {unread} new") : Loc.T("Inbox"), 24, CareerStyle.Ink));
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 4);
        Control? first = null;
        foreach (var mail in mails)
        {
            var row = MailRow(mail, !IsRead(mail.Id));
            first ??= row;
            rows.AddChild(row);
        }
        body.AddChild(rows);
        PadFocus.Prefer(first);
        if (!Career.HasCareer) return;

        var now = Career.Now;
        if (CareerRules.DailiesLeft(State, World, now) == 0)
        {
            var tomorrow = DateTime.SpecifyKind(CareerRules.DayOf(now).AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc) - now;
            body.AddChild(CareerStyle.Text(Loc.T($"No more challenges today: you played your {World.Content.Dailies.PerDay} daily matches. "
                + $"New challenges come in {(int)tomorrow.TotalHours} h {tomorrow.Minutes} min (midnight UTC)."), 20, CareerStyle.InkDim, wrap: true));
        }
        Record(body);
    }

    /// <summary>A line of the inbox: new mail marked and in dark ink, the sender, the subject and the day.</summary>
    private Button MailRow(Mail mail, bool unread)
    {
        var row = new Button { FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand, CustomMinimumSize = new Vector2(0, 40) };
        var face = CareerStyle.Box(unread ? Colors.White : CareerStyle.Page.Darkened(0.03f), CareerStyle.Chrome, 1, 3);
        row.AddThemeStyleboxOverride("normal", face);
        row.AddThemeStyleboxOverride("hover", CareerStyle.Box(CareerStyle.Selection.Lightened(0.4f), CareerStyle.Chrome, 1, 3));
        row.AddThemeStyleboxOverride("pressed", CareerStyle.Box(CareerStyle.Selection, CareerStyle.Chrome, 1, 3));
        row.AddThemeStyleboxOverride("focus", CareerStyle.Box(Colors.Transparent, CareerStyle.TitleBar, 2, 3));
        var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorBottom = 1, OffsetLeft = 10, OffsetRight = -10 };
        line.AddThemeConstantOverride("separation", 14);
        var ink = unread ? CareerStyle.Ink : CareerStyle.InkDim;
        var dot = CareerStyle.Text(unread ? "●" : "", 16, CareerStyle.Link);
        dot.CustomMinimumSize = new Vector2(16, 0);
        var from = CareerStyle.Text(mail.From, 18, ink);
        from.CustomMinimumSize = new Vector2(250, 0);
        from.ClipText = true;
        from.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var subject = CareerStyle.Text(mail.Subject, 18, ink);
        subject.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        subject.ClipText = true;
        subject.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var day = CareerStyle.Text(mail.Day == Today ? Loc.T("Today") : Loc.T($"{mail.Day:MMM d}"), 16, CareerStyle.InkDim);
        foreach (var label in new[] { dot, from, subject, day })
        {
            label.VerticalAlignment = VerticalAlignment.Center;
            label.SizeFlagsVertical = SizeFlags.Fill;
            line.AddChild(label);
        }
        row.AddChild(line);
        row.Pressed += () =>
        {
            _mailOpen = mail.Id;
            MarkRead(mail.Id);
            ShowWebPage();
        };
        return row;
    }

    private void MailMessage(VBoxContainer body, Mail mail)
    {
        MarkRead(mail.Id);
        var back = CareerStyle.LinkButton(Loc.T("< Inbox"), false, 20);
        CareerStyle.Slim(back, 0);
        back.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        back.Pressed += () => { _mailOpen = null; ShowWebPage(); };
        // The way back and who sent it share a line, leaving the room to the mail itself.
        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 16);
        top.AddChild(back);
        var from = CareerStyle.Text(Loc.T($"From: {mail.From}    ·    {mail.Day:dddd, MMMM d}"), 18, CareerStyle.InkDim);
        from.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        from.HorizontalAlignment = HorizontalAlignment.Right;
        from.VerticalAlignment = VerticalAlignment.Center;
        from.ClipText = true;
        from.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        top.AddChild(from);
        body.AddChild(top);
        body.AddChild(CareerStyle.Text(mail.Subject, 26, CareerStyle.Ink, wrap: true));
        body.AddChild(new HSeparator());
        body.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
        var text = new VBoxContainer();
        text.AddThemeConstantOverride("separation", 12);
        // A mail longer than the screen scrolls at its own size: the page is never drawn smaller for it.
        body.AddChild(Scrolled(text));
        mail.Body(text);
        PadFocus.Prefer(back);
        // The answer (a button in the mail) takes the focus when there is one.
        if (text.FindChildren("*", nameof(Button), true, false).OfType<Button>().FirstOrDefault(b => !b.Disabled) is { } answer) PadFocus.Prefer(answer);
    }

    // ---------------------------------------------------------------- choosing the first deck

    /// <summary>A starter deck on the sign-up page's shelf: its key card, its name, its style and how easy it is to play.</summary>
    private Control StarterTile(string deck)
    {
        var list = World.Deck(deck);
        var pitch = World.Content.Starter.Pitches.GetValueOrDefault(deck);
        var title = DeckTitle(deck);
        var tile = new Button { FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand, CustomMinimumSize = new Vector2(176, 338), TooltipText = title };
        tile.AddThemeStyleboxOverride("normal", CareerStyle.Box(Colors.White, CareerStyle.Chrome, 1, 6));
        tile.AddThemeStyleboxOverride("hover", CareerStyle.Box(CareerStyle.Selection.Lightened(0.4f), CareerStyle.TitleBar, 2, 6));
        tile.AddThemeStyleboxOverride("pressed", CareerStyle.Box(CareerStyle.Selection, CareerStyle.TitleBar, 2, 6));
        tile.AddThemeStyleboxOverride("focus", CareerStyle.Box(Colors.Transparent, CareerStyle.TitleBar, 3, 6));
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorBottom = 1, OffsetLeft = 8, OffsetTop = 8, OffsetRight = -8, OffsetBottom = -6 };
        column.AddThemeConstantOverride("separation", 4);
        var card = new CardNode { CustomMinimumSize = new Vector2(150, 210), Size = new Vector2(150, 210), MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        card.Setup(ViewOf(DefinitionOf(KeyCard(list, pitch))), showCostPips: false);
        column.AddChild(card);
        var name = CareerStyle.Text(OfficialName(deck), 17, CareerStyle.Ink, wrap: true);
        var about = CareerStyle.Text(pitch is null ? DeckColors(list) : Loc.Content(pitch.Style) + "  ·  " + Math.Clamp(pitch.Difficulty, 1, 3) switch { 1 => Loc.T("Easy"), 2 => Loc.T("Medium"), _ => Loc.T("Advanced") }, 13, CareerStyle.InkDim, wrap: true);
        foreach (var label in new[] { name, about })
        {
            label.HorizontalAlignment = HorizontalAlignment.Center;
            column.AddChild(label);
        }
        tile.AddChild(column);
        tile.Pressed += () => ShowDeckWindow(deck);
        return tile;
    }

    /// <summary>The deck's own name without the product ("Cat Attack" of "Cat Attack (Foundations Starter Deck)").</summary>
    private static string OfficialName(string deck)
    {
        var title = DeckTitle(deck);
        int paren = title.IndexOf(" (", StringComparison.Ordinal);
        return paren > 0 && World.OfficialDeckTitle(deck) is not null ? title[..paren] : title;
    }

    private static string Difficulty(int level) => Math.Clamp(level, 1, 3) switch
    {
        1 => Loc.T("Easy to play"),
        2 => Loc.T("Some experience helps"),
        _ => Loc.T("For experienced players"),
    };

    /// <summary>The deck's printing of its key card; without a pitch, its most valuable card.</summary>
    private static CardKey KeyCard(DeckList deck, DeckPitch? pitch) => CardKey.Of(
        (pitch is null ? null : deck.Main.FirstOrDefault(e => e.Name == pitch.KeyCard))
        ?? deck.Main.Where(e => !World.IsBasicLand(e.Name)).OrderByDescending(e => World.Value(CardKey.Of(e))).First());

    /// <summary>
    /// A starter deck's window over the screen: its key card large, what the deck is about in plain words, a few more of
    /// its cards, and the choice: take it (the career starts and the owner's tour begins) or look at the others.
    /// </summary>
    private void ShowDeckWindow(string deck)
    {
        var list = World.Deck(deck);
        var pitch = World.Content.Starter.Pitches.GetValueOrDefault(deck);
        var title = DeckTitle(deck);
        var overlay = new Control { ZIndex = 80, MouseFilter = MouseFilterEnum.Stop };
        overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        overlay.AddChild(new ColorRect { Color = new Color(0, 0, 0, 0.72f), AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore });
        var center = new CenterContainer { AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore };
        overlay.AddChild(center);
        var sheet = new PanelContainer { Theme = CareerStyle.Notes };
        sheet.AddThemeStyleboxOverride("panel", CareerStyle.Box(CareerStyle.Paper, CareerStyle.PaperEdge, 3, 10, 22));
        center.AddChild(sheet);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 26);
        sheet.AddChild(row);

        // The key card, as large as the screen allows.
        var screen = GetViewportRect().Size;
        float height = Math.Min(460, screen.Y - 140);
        var size = new Vector2(height * 0.717f, height);
        var card = new CardNode { CustomMinimumSize = size, Size = size, SharpImage = true, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        card.Setup(ViewOf(DefinitionOf(KeyCard(list, pitch))), showCostPips: false);
        row.AddChild(card);

        var column = new VBoxContainer { CustomMinimumSize = new Vector2(Math.Min(520, screen.X - size.X - 140), 0) };
        column.AddThemeConstantOverride("separation", 12);
        row.AddChild(column);
        column.AddChild(CareerStyle.Text(OfficialName(deck), 34, CareerStyle.Ink, wrap: true));
        column.AddChild(CareerStyle.Text(pitch is null ? DeckColors(list) : $"{Loc.Content(pitch.Style)}  ·  {DeckColors(list)}  ·  {Difficulty(pitch.Difficulty)}", 18, CareerStyle.PaperEdge, wrap: true));
        if (pitch is { Text.Length: > 0 })
        {
            var about = CareerStyle.Text(Fill(pitch.Text), 20, CareerStyle.Ink, wrap: true);
            column.AddChild(about);
        }
        column.AddChild(CareerStyle.Text(DeckSummary(list) + ".", 16, CareerStyle.InkDim, wrap: true));
        if (pitch is { Also.Count: > 0 })
        {
            column.AddChild(CareerStyle.Text(Loc.T("Also in the deck:"), 18, CareerStyle.Ink));
            var also = new HBoxContainer();
            also.AddThemeConstantOverride("separation", 8);
            foreach (var other in pitch.Also)
                if (list.Main.FirstOrDefault(e => e.Name == other) is { } entry)
                {
                    var small = new CardNode { CustomMinimumSize = new Vector2(100, 140), Size = new Vector2(100, 140) };
                    var definition = DefinitionOf(CardKey.Of(entry));
                    small.Setup(ViewOf(definition), showCostPips: false);
                    small.MouseEntered += () => ShowPreview(definition, small);
                    small.MouseExited += () => _preview.Visible = false;
                    also.AddChild(small);
                }
            column.AddChild(also);
        }
        column.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        void Close()
        {
            _preview.Visible = false;
            overlay.QueueFree();
        }
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 14);
        var take = CareerStyle.Button(Loc.T("Take this deck"), () =>
        {
            Close();
            Try(() =>
            {
                Career.Start(deck, title);
                MarkRead("welcome");
                _site = Site.Mail;
                _mailOpen = null;
                UpdateHud();
                StartTour();
            });
        }, 22, primary: true);
        var others = CareerStyle.Button(Loc.T("Look at the others"), Close, 22);
        PadFocus.BackButton(others);
        buttons.AddChild(take);
        buttons.AddChild(others);
        column.AddChild(buttons);
        AddChild(overlay);
        PadFocus.Cover(overlay, take);
    }

    /// <summary>The mailbox's icon: a white envelope on the title bar's blue.</summary>
    private const string MailIconSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">
          <circle cx="50" cy="50" r="48" fill="#24345e"/>
          <rect x="20" y="31" width="60" height="40" fill="#f4f1ea"/>
          <polyline points="20,31 50,55 80,31" fill="none" stroke="#24345e" stroke-width="5"/>
          <polyline points="20,71 41,49" fill="none" stroke="#c9c2b3" stroke-width="3"/>
          <polyline points="80,71 59,49" fill="none" stroke="#c9c2b3" stroke-width="3"/>
        </svg>
        """;
}
