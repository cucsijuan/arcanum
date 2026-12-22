// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Career;
using Arcanum.Data.Limited;
using Arcanum.UI.Board;
using Arcanum.UI.Menu;
using Godot;

namespace Arcanum.UI.Career;

/// <summary>
/// The drop shop (see <see cref="CareerDrops"/>), the computer's third website: the next drop with a countdown to its
/// opening, its products, the queue that lets the player in once it opens, and the player's orders. What arrives comes
/// by mail and opens like a booster.
/// </summary>
public partial class CareerScreen
{
    private static readonly Color DropBlack = new("0b0b0d");
    private static readonly Color DropPanel = new("17161b");
    private static readonly Color DropLine = new("3a3528");
    private static readonly Color DropGold = new("dcbc7c");
    private static readonly Color DropText = new("ece6d8");
    private static readonly Color DropDim = new("948d7d");
    private static readonly Color DropRed = new("d9534f");
    private static readonly Color DropSpecial = new("9b7fe0");

    private DateTime? _dropQueueUntil;   // in the queue until then
    private int _dropQueueFrom;          // players ahead when the queue started
    private (DateOnly Day, int Opening)? _dropInside; // let in for this drop day's opening
    private string? _dropProduct;        // a product's page open, or null
    private string _dropStamp = "";      // what the page showed (rebuilt when it changes)
    private Label? _dropClock;
    private ProgressBar? _dropQueueBar;
    private Label? _dropQueueText;
    private static readonly Dictionary<string, ImageTexture?> DropPictures = new();

    private bool DropsOpen => Career.HasCareer && CareerDrops.Open(World, CareerRules.DayOf(Career.Now));

    /// <summary>A picture of the module (the shop's logo or pack), or null when it has none.</summary>
    private static ImageTexture? DropPicture(string? path)
    {
        if (string.IsNullOrEmpty(path) || Career.ModuleDirectory is not { } dir) return null;
        if (DropPictures.TryGetValue(path, out var kept)) return kept;
        var file = System.IO.Path.Combine(dir, path);
        var image = System.IO.File.Exists(file) ? Image.LoadFromFile(file) : null;
        return DropPictures[path] = image is null ? null : ImageTexture.CreateFromImage(image);
    }

    /// <summary>The opening of a drop day the time is in (its index), or -1 before the first.</summary>
    private int OpeningAt(DateOnly day, DateTime utc) => CareerDrops.Openings(World, day).Count(o => o <= utc) - 1;

    private void DropsSite()
    {
        var shop = World.Content.Drops;
        var now = Career.Now;
        var page = WebPageBox(DropBlack, 0);
        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 0);
        page.AddChild(outer);

        // Header: the logo in the middle of a black bar, the cash on the right.
        var header = new PanelContainer();
        var headerBox = CareerStyle.Box(DropBlack, null, 0, 0, 10);
        headerBox.BorderColor = DropLine;
        headerBox.BorderWidthBottom = 2;
        header.AddThemeStyleboxOverride("panel", headerBox);
        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 16);
        var left = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        top.AddChild(left);
        if (DropPicture(shop.Logo) is { } logo)
            top.AddChild(new TextureRect { Texture = logo, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(220, 124) });
        else top.AddChild(CareerStyle.Text(shop.Name.ToUpperInvariant(), 40, DropGold));
        var right = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.End };
        var cash = CareerStyle.Text(Loc.T($"You have {CareerRules.Money(State.Cash)}"), 18, DropText);
        cash.VerticalAlignment = VerticalAlignment.Center;
        right.AddChild(cash);
        top.AddChild(right);
        header.AddChild(top);

        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 16);
        var padded = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) padded.AddThemeConstantOverride("margin_" + side, 20);
        padded.AddChild(body);
        if (Settings.SmallScreen)
        {
            // A handheld's page is short: the header scrolls away with the page instead of taking a third of it.
            var whole = new VBoxContainer();
            whole.AddThemeConstantOverride("separation", 0);
            whole.AddChild(header);
            whole.AddChild(padded);
            outer.AddChild(Scrolled(whole));
        }
        else
        {
            outer.AddChild(header);
            outer.AddChild(Scrolled(padded));
        }

        if (shop.Tagline.Length > 0)
        {
            var tagline = CareerStyle.Text(Loc.Content(shop.Tagline), 18, DropDim, wrap: true);
            tagline.HorizontalAlignment = HorizontalAlignment.Center;
            body.AddChild(tagline);
        }

        var current = CareerDrops.Current(World, now);
        if (current is not { } drop)
        {
            body.AddChild(DropPanelBox(CareerStyle.Text(Loc.T("No drop is scheduled yet. Come back soon."), 22, DropText, wrap: true)));
            DropOrders(body, now);
            DropIntro(body);
            return;
        }

        var product = _dropProduct is { } id ? drop.Drop.Product(id) : null;
        if (product is null) _dropProduct = null;
        DropHero(body, drop.Day, drop.Drop, now);
        if (product is not null) DropProductPage(body, drop.Day, product, now);
        else DropGrid(body, drop.Day, drop.Drop, now);
        DropOrders(body, now);
        DropIntro(body);
        _dropStamp = DropStampOf(drop.Day, drop.Drop, now);

        // The clock ticks every second; the page is built again when anything it shows changes state.
        var timer = new Godot.Timer { WaitTime = 1, Autostart = true };
        timer.Timeout += () =>
        {
            if (_site != Site.Drops || !IsInstanceValid(page)) return;
            var at = Career.Now;
            if (DropStampOf(drop.Day, drop.Drop, at) != _dropStamp) { ShowWebPage(); return; }
            if (_dropClock is not null && IsInstanceValid(_dropClock)) _dropClock.Text = DropClockText(drop.Day, at);
            if (_dropQueueUntil is { } until && _dropQueueBar is not null && IsInstanceValid(_dropQueueBar))
            {
                double done = 1 - Math.Clamp((until - at).TotalSeconds / Math.Max(1, shop.QueueSeconds), 0, 1);
                _dropQueueBar.Value = done * 100;
                if (_dropQueueText is not null) _dropQueueText.Text = Loc.T($"Players ahead of you: {(int)Math.Round(_dropQueueFrom * (1 - done)):N0}");
            }
        };
        page.AddChild(timer);
    }

    /// <summary>What the page shows of the drop at a time, as text: when it changes, the page is built again.</summary>
    private string DropStampOf(DateOnly day, Drop drop, DateTime utc)
    {
        bool queued = _dropQueueUntil is { } until && utc < until;
        if (_dropQueueUntil is { } done && utc >= done)
        {
            _dropQueueUntil = null;
            _dropInside = (day, OpeningAt(day, utc));
            queued = false;
        }
        bool inside = _dropInside == (day, OpeningAt(day, utc));
        return $"{day}|{OpeningAt(day, utc)}|{queued}|{inside}|" + string.Join(",", drop.Products.Select(p => (int)CareerDrops.Status(World, day, p, utc)))
            + "|" + (int)Math.Floor(drop.Products.Where(p => CareerDrops.Status(World, day, p, utc) == DropStatus.Open).Select(p => CareerDrops.StockLeft(World, day, p, utc)).DefaultIfEmpty(1).Min() * 20);
    }

    /// <summary>"02d 14h 07m 31s" to the next thing the drop day waits for: its opening, the next opening, or the end of the sale.</summary>
    private string DropClockText(DateOnly day, DateTime utc)
    {
        var target = DropClockTarget(day, utc).At;
        var left = target - utc;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return $"{(int)left.TotalDays:00}d  {left.Hours:00}h  {left.Minutes:00}m  {left.Seconds:00}s";
    }

    private (DateTime At, string What) DropClockTarget(DateOnly day, DateTime utc)
    {
        var openings = CareerDrops.Openings(World, day);
        if (utc < openings[0]) return (openings[0], Loc.T("The drop opens in"));
        var hot = TimeSpan.FromMinutes(World.Content.Drops.HotMinutes);
        if (openings.FirstOrDefault(o => utc >= o && utc < o + hot) is var live && live != default) return (live + hot, Loc.T("The most wanted sell out in"));
        if (openings.FirstOrDefault(o => o > utc) is var next && next != default) return (next, Loc.T("The most wanted come back in"));
        return (CareerDrops.Closes(World, day), Loc.T("The drop closes in"));
    }

    /// <summary>A UTC time as the player's local time ("Tue Dec 16, 18:00 UTC (15:00 your time)").</summary>
    private static string DropTime(DateTime utc)
    {
        var bias = Time.GetTimeZoneFromSystem().TryGetValue("bias", out var b) ? b.AsInt32() : 0;
        var local = utc.AddMinutes(bias);
        return bias == 0 ? Loc.T($"{utc:ddd MMM d}, {utc:HH:mm} UTC") : Loc.T($"{utc:ddd MMM d}, {utc:HH:mm} UTC ({local:HH:mm} your time)");
    }

    private static PanelContainer DropPanelBox(Control content, Color? border = null)
    {
        var panel = new PanelContainer();
        var box = CareerStyle.Box(DropPanel, border ?? DropLine, 2, 6, 18);
        panel.AddThemeStyleboxOverride("panel", box);
        panel.AddChild(content);
        return panel;
    }

    private static Button DropButton(string text, Action pressed, int size = 22, bool gold = true)
    {
        var button = CareerStyle.Button(text, pressed, size);
        var face = gold ? DropGold : DropPanel.Lightened(0.15f);
        foreach (var (state, color) in new[] { ("normal", face), ("hover", face.Lightened(0.12f)), ("pressed", face.Darkened(0.12f)), ("focus", face.Lightened(0.12f)) })
        {
            var box = CareerStyle.Box(color, gold ? DropGold.Darkened(0.4f) : DropLine, 2, 4, 0);
            box.ContentMarginLeft = box.ContentMarginRight = 22;
            box.ContentMarginTop = box.ContentMarginBottom = 8;
            button.AddThemeStyleboxOverride(state, box);
        }
        button.AddThemeStyleboxOverride("disabled", CareerStyle.Box(DropPanel, DropLine, 2, 4, 8));
        foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
            button.AddThemeColorOverride(name, gold ? DropBlack : DropText);
        button.AddThemeColorOverride("font_disabled_color", DropDim);
        return button;
    }

    /// <summary>The drop's banner: when it opens, the countdown and, once it is open, the way in (the queue).</summary>
    private void DropHero(VBoxContainer body, DateOnly day, Drop drop, DateTime now)
    {
        var shop = World.Content.Drops;
        var openings = CareerDrops.Openings(World, day);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        bool upcoming = now < openings[0];
        var heading = CareerStyle.Text(upcoming ? Loc.T("NEXT DROP") : Loc.T("LIVE NOW"), 20, upcoming ? DropDim : DropRed);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(heading);
        var title = CareerStyle.Text($"{shop.Name}: {DropTitle(drop)}", 32, DropGold, wrap: true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(title);
        var (_, what) = DropClockTarget(day, now);
        var clockLabel = CareerStyle.Text(what, 18, DropDim);
        clockLabel.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(clockLabel);
        _dropClock = CareerStyle.Text(DropClockText(day, now), 44, DropText);
        _dropClock.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(_dropClock);
        var times = string.Join("   ·   ", openings.Select(DropTime));
        var when = CareerStyle.Text(Loc.T($"Opens {times}"), 16, DropDim, wrap: true);
        when.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(when);
        var rule = CareerStyle.Text(Loc.T($"The most wanted ({drop.Products.Count(p => p.Hot)} of {drop.Products.Count}) are on sale only in the first {shop.HotMinutes} minutes of each opening; the rest for {shop.RegularHours} hours. Up to {shop.Limit} of each per player."), 16, DropDim, wrap: true);
        rule.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(rule);

        if (!upcoming && now < CareerDrops.Closes(World, day))
        {
            int opening = OpeningAt(day, now);
            if (_dropQueueUntil is { } until && now < until)
            {
                var queue = new VBoxContainer();
                queue.AddThemeConstantOverride("separation", 6);
                queue.AddChild(CareerStyle.Text(Loc.T("You're in line. Don't close this page."), 22, DropText, wrap: true));
                _dropQueueBar = new ProgressBar { MinValue = 0, MaxValue = 100, ShowPercentage = false, CustomMinimumSize = new Vector2(520, 22) };
                _dropQueueBar.AddThemeStyleboxOverride("background", CareerStyle.Box(DropBlack, DropLine, 2, 4));
                _dropQueueBar.AddThemeStyleboxOverride("fill", CareerStyle.Box(DropGold, null, 0, 4));
                queue.AddChild(_dropQueueBar);
                _dropQueueText = CareerStyle.Text(Loc.T($"Players ahead of you: {_dropQueueFrom:N0}"), 18, DropDim, wrap: true);
                queue.AddChild(_dropQueueText);
                var holder = new CenterContainer();
                holder.AddChild(queue);
                column.AddChild(holder);
                ScrollIntoView(holder);
            }
            else if (_dropInside != (day, opening))
            {
                var enter = DropButton(Loc.T("ENTER THE DROP"), () =>
                {
                    _dropQueueUntil = Career.Now.AddSeconds(Math.Max(0, shop.QueueSeconds));
                    _dropQueueFrom = 900 + (int)(CareerRandom.For(State.Seed, "dropQueue", day.DayNumber, opening).NextDouble() * 8000);
                    ShowWebPage();
                }, 26);
                var holder = new CenterContainer();
                holder.AddChild(enter);
                column.AddChild(holder);
                PadFocus.Prefer(enter);
            }
            else
            {
                var inLabel = CareerStyle.Text(Loc.T("You're in."), 20, DropGold, wrap: true);
                inLabel.HorizontalAlignment = HorizontalAlignment.Center;
                column.AddChild(inLabel);
            }
        }
        body.AddChild(DropPanelBox(column, upcoming ? DropLine : DropGold.Darkened(0.3f)));
    }

    /// <summary>A drop's title: its first product's name, and how many others come with it.</summary>
    private static string DropTitle(Drop drop)
    {
        var names = drop.Products.Where(p => !p.Special).Select(p => p.Name.EndsWith(" Foil", StringComparison.Ordinal) ? p.Name[..^5] : p.Name).Distinct().ToList();
        return names.Count == 1 ? names[0] : Loc.T($"{names[0]} and {names.Count - 1} more");
    }

    private void DropGrid(VBoxContainer body, DateOnly day, Drop drop, DateTime now)
    {
        var flow = new HFlowContainer { Alignment = FlowContainer.AlignmentMode.Center };
        flow.AddThemeConstantOverride("h_separation", 16);
        flow.AddThemeConstantOverride("v_separation", 16);
        // The most wanted first, the drop special last.
        foreach (var product in drop.Products.OrderBy(p => p.Special).ThenByDescending(p => p.Hot).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            flow.AddChild(DropTile(day, product, now));
        body.AddChild(flow);
    }

    /// <summary>A product's tile: its first card, name, price, tags and where its sale stands.</summary>
    private Control DropTile(DateOnly day, DropProduct product, DateTime now)
    {
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(260, 0) };
        column.AddThemeConstantOverride("separation", 6);
        var pictureRow = new CenterContainer();
        var holder = new Control { CustomMinimumSize = TileSize };
        var node = new CardNode { Size = TileSize };
        holder.AddChild(node);
        node.Setup(ViewOf(DefinitionOf(product.Cards[0])), showCostPips: false);
        node.HoverStarted += _ => ShowPreview(DefinitionOf(product.Cards[0]), holder);
        node.HoverEnded += _ => _preview.Visible = false;
        pictureRow.AddChild(holder);
        column.AddChild(pictureRow);
        var name = CareerStyle.Text(product.Name, 20, DropText, wrap: true);
        name.CustomMinimumSize = new Vector2(260, 0);
        column.AddChild(name);
        var tags = new HBoxContainer();
        tags.AddThemeConstantOverride("separation", 8);
        if (product.Special) tags.AddChild(DropTag(Loc.T("DROP SPECIAL"), DropSpecial));
        if (product.Hot) tags.AddChild(DropTag(Loc.T("MOST WANTED"), DropRed));
        if (product.Foil) tags.AddChild(DropTag(Loc.T("FOIL"), DropGold));
        tags.AddChild(CareerStyle.Text(CareerRules.Money(product.Price), 20, DropGold));
        column.AddChild(tags);
        column.AddChild(CareerStyle.Text(product.Bonus.Count > 0 ? Loc.T($"{product.Cards.Count} cards + a bonus card") : Loc.T($"{product.Cards.Count} cards"), 16, DropDim));
        column.AddChild(DropSaleLine(day, product, now));
        var details = DropButton(Loc.T("See the cards"), () => { _dropProduct = product.Id; ShowWebPage(); }, 16, gold: false);
        details.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        column.AddChild(details);
        var panel = DropPanelBox(column);
        return panel;
    }

    private static PanelContainer DropTag(string text, Color color)
    {
        var panel = new PanelContainer();
        var box = CareerStyle.Box(Colors.Transparent, color, 2, 3, 0);
        box.ContentMarginLeft = box.ContentMarginRight = 6;
        box.ContentMarginTop = box.ContentMarginBottom = 1;
        panel.AddThemeStyleboxOverride("panel", box);
        panel.AddChild(CareerStyle.Text(text, 14, color));
        return panel;
    }

    /// <summary>Where a product's sale stands, with its Order button when the player is in.</summary>
    private Control DropSaleLine(DateOnly day, DropProduct product, DateTime now)
    {
        var shop = World.Content.Drops;
        var status = CareerDrops.Status(World, day, product, now);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        switch (status)
        {
            case DropStatus.Upcoming:
                column.AddChild(CareerStyle.Text(Loc.T("Coming soon"), 18, DropDim));
                break;
            case DropStatus.Restocking:
                var next = CareerDrops.Openings(World, day).First(o => o > now);
                column.AddChild(CareerStyle.Text(Loc.T($"Sold out. More at {next:HH:mm} UTC"), 18, DropRed, wrap: true));
                break;
            case DropStatus.SoldOut:
                column.AddChild(CareerStyle.Text(Loc.T("SOLD OUT"), 20, DropRed));
                break;
            default:
                double stock = CareerDrops.StockLeft(World, day, product, now);
                var bar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = stock * 100, ShowPercentage = false, CustomMinimumSize = new Vector2(240, 12) };
                bar.AddThemeStyleboxOverride("background", CareerStyle.Box(DropBlack, DropLine, 1, 3));
                bar.AddThemeStyleboxOverride("fill", CareerStyle.Box(stock < 0.25 ? DropRed : DropGold, null, 0, 3));
                column.AddChild(bar);
                column.AddChild(CareerStyle.Text(stock < 0.25 ? Loc.T("Almost gone!") : Loc.T($"{stock:P0} left"), 16, stock < 0.25 ? DropRed : DropDim));
                int ordered = CareerDrops.Ordered(State, day, product.Id);
                if (_dropInside != (day, OpeningAt(day, now))) break;
                if (ordered >= shop.Limit)
                {
                    column.AddChild(CareerStyle.Text(Loc.T("Ordered: it arrives tomorrow"), 18, DropGold));
                    break;
                }
                var order = DropButton(Loc.T($"ORDER  {CareerRules.Money(product.Price)}"), () => OrderDrop(day, product), 20);
                order.Disabled = State.Cash < product.Price;
                if (order.Disabled) order.TooltipText = Loc.T("Not enough cash.");
                order.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                column.AddChild(order);
                break;
        }
        return column;
    }

    private void OrderDrop(DateOnly day, DropProduct product)
    {
        try { Career.Do(new BuyDrop(Career.Now, day, product.Id)); }
        catch (CareerRuleException e)
        {
            MenuKit.Toast(this, Loc.Said(e.Message));
            ShowWebPage();
            return;
        }
        Refresh();
        MenuKit.Toast(this, Loc.T($"Ordered {product.Name}! It arrives in your mailbox tomorrow."));
        ShowWebPage();
    }

    /// <summary>A product's page: every card it holds, its bonus card's odds and its sale.</summary>
    private void DropProductPage(VBoxContainer body, DateOnly day, DropProduct product, DateTime now)
    {
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 12);
        var back = DropButton(Loc.T("<  Back to the drop"), () => { _dropProduct = null; ShowWebPage(); }, 16, gold: false);
        back.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        PadFocus.BackButton(back);
        column.AddChild(back);
        column.AddChild(CareerStyle.Text(product.Name, 30, DropGold, wrap: true));
        var tags = new HBoxContainer();
        tags.AddThemeConstantOverride("separation", 8);
        if (product.Special) tags.AddChild(DropTag(Loc.T("DROP SPECIAL"), DropSpecial));
        if (product.Hot) tags.AddChild(DropTag(Loc.T("MOST WANTED"), DropRed));
        if (product.Foil) tags.AddChild(DropTag(Loc.T("FOIL"), DropGold));
        tags.AddChild(CareerStyle.Text(CareerRules.Money(product.Price), 22, DropGold));
        column.AddChild(tags);
        var flow = new HFlowContainer { Alignment = FlowContainer.AlignmentMode.Center };
        flow.AddThemeConstantOverride("h_separation", 12);
        flow.AddThemeConstantOverride("v_separation", 12);
        foreach (var card in product.Cards.Distinct())
        {
            var key = card;
            var cell = new VBoxContainer();
            var holder = new Control { CustomMinimumSize = TileSize };
            var node = new CardNode { Size = TileSize };
            holder.AddChild(node);
            node.Setup(ViewOf(DefinitionOf(key)), showCostPips: false);
            node.HoverStarted += _ => ShowPreview(DefinitionOf(key), holder);
            node.HoverEnded += _ => _preview.Visible = false;
            PadFocus.Pressable(node);
            cell.AddChild(holder);
            int copies = product.Cards.Count(c => c == key);
            if (copies > 1) cell.AddChild(CareerStyle.Text($"x{copies}", 16, DropDim));
            flow.AddChild(cell);
        }
        column.AddChild(flow);
        if (product.Bonus.Count > 0)
        {
            int total = product.Bonus.Sum(b => b.Weight);
            column.AddChild(CareerStyle.Text(Loc.T($"Plus one bonus card, drawn from {product.Bonus.Count}:"), 18, DropText, wrap: true));
            column.AddChild(CareerStyle.Text(string.Join(", ", product.Bonus.Select(b => b.Weight * product.Bonus.Count == total ? b.Card.Name : $"{b.Card.Name} ({(double)b.Weight / total:P0})")), 16, DropDim, wrap: true));
        }
        column.AddChild(DropSaleLine(day, product, now));
        body.AddChild(DropPanelBox(column));
    }

    /// <summary>Scrolls the page to show a part of it once it's laid out (the queue is below the fold on a small screen).</summary>
    private async void ScrollIntoView(Control control)
    {
        for (int frame = 0; frame < 2; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!IsInstanceValid(control) || !control.IsInsideTree()) return;
        for (var up = control.GetParent(); up != null; up = up.GetParent())
            if (up is ScrollContainer scroll)
            {
                scroll.EnsureControlVisible(control);
                return;
            }
    }

    /// <summary>The player's orders: on their way, and arrived ones waiting in the mailbox.</summary>
    private void DropOrders(VBoxContainer body, DateTime now)
    {
        var today = CareerRules.DayOf(now);
        var waiting = CareerDrops.OnTheWay(State, today).Concat(CareerDrops.Arrived(State, today)).ToList();
        if (waiting.Count == 0) return;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        column.AddChild(CareerStyle.Text(Loc.T("YOUR ORDERS"), 18, DropDim));
        foreach (var order in waiting)
        {
            var name = World.Drops.Find(order.Drop)?.Product(order.Product)?.Name ?? order.Product;
            column.AddChild(CareerStyle.Text(order.Bought >= today ? Loc.T($"{name}: on its way, arrives tomorrow") : Loc.T($"{name}: in your mailbox"), 18, order.Bought >= today ? DropText : DropGold, wrap: true));
        }
        body.AddChild(DropPanelBox(column));
    }

    private void DropIntro(VBoxContainer body)
    {
        var shop = World.Content.Drops;
        if (shop.Intro.Count == 0) return;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        column.AddChild(CareerStyle.Text(Loc.T("HOW DROPS WORK"), 18, DropDim));
        foreach (var paragraph in shop.Intro) column.AddChild(CareerStyle.Text(Fill(paragraph, ("shop", shop.Name)), 17, DropText, wrap: true));
        body.AddChild(DropPanelBox(column));
    }

    // ---------------------------------------------------------------- orders in the mailbox

    /// <summary>The mails of the orders that have arrived, newest first.</summary>
    private IEnumerable<Mail> DropMails()
    {
        var shop = World.Content.Drops;
        foreach (var order in State.DropOrders.Where(o => o.Bought < Today).Reverse())
        {
            var product = World.Drops.Find(order.Drop)?.Product(order.Product);
            if (product is null) continue;
            var extra = new[] { ("product", product.Name), ("shop", shop.Name) };
            int id = order.Id;
            yield return new Mail($"drop:{id}", shop.Name, Fill(shop.MailSubject, extra), order.Bought.AddDays(1), page =>
            {
                Paragraphs(page, shop.Mail, extra);
                if (State.DropOrders.FirstOrDefault(o => o.Id == id) is { Opened: true })
                {
                    page.AddChild(CareerStyle.Text(Loc.T("You opened this pack."), 20, CareerStyle.Good));
                    return;
                }
                var open = CareerStyle.Button(Loc.T("Open your pack  >>"), () => OpenDropOrder(id), 22, primary: true);
                open.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                page.AddChild(open);
                PadFocus.Prefer(open);
            });
        }
    }

    /// <summary>Opens an order that arrived, like a booster, with the shop's pack.</summary>
    private void OpenDropOrder(int id)
    {
        var shop = World.Content.Drops;
        var order = State.DropOrders.FirstOrDefault(o => o.Id == id);
        if (order is null) return;
        var product = CareerRules.DropProductOf(World, order);
        List<PoolCard> cards;
        try { cards = Career.Do(new OpenDrop(Career.Now, id)).Cards.ToList(); }
        catch (CareerRuleException e)
        {
            MenuKit.Toast(this, Loc.Said(e.Message));
            return;
        }
        Refresh();
        if (_web is not null) ShowWebPage();
        BoosterOpening? opening = null;
        if (BoosterOpening.Available && Settings.Current.BoosterOpening != "skip")
        {
            var seals = shop.PackSeals.Count == 2 ? (shop.PackSeals[0], shop.PackSeals[1]) : (0.07, 0.06);
            opening = new BoosterOpening(null, seals, DropPicture(shop.Pack) is null ? product.Name : "", automatic: Settings.Current.BoosterOpening == "auto")
            {
                Picture = DropPicture(shop.Pack)?.GetImage(),
            };
        }
        var next = CareerDrops.Arrived(State, Today).FirstOrDefault();
        int left = CareerDrops.Arrived(State, Today).Count();
        ShowOpened(product.Name, cards, opening, Loc.T($"Open another ({left} left)"), next is null ? null : () => OpenDropOrder(next.Id));
    }

    /// <summary>The drop shop's icon: a dungeon door under an arch, gold on black.</summary>
    private const string DropIconSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">
          <circle cx="50" cy="50" r="48" fill="#0b0b0d"/>
          <circle cx="50" cy="50" r="45" fill="none" stroke="#dcbc7c" stroke-width="3"/>
          <path d="M30,78 L30,46 A20,20 0 0,1 70,46 L70,78 Z" fill="#dcbc7c"/>
          <path d="M36,78 L36,47 A14,14 0 0,1 64,47 L64,78 Z" fill="#0b0b0d"/>
          <rect x="49" y="34" width="2" height="44" fill="#dcbc7c"/>
          <rect x="36" y="56" width="28" height="2" fill="#dcbc7c"/>
          <circle cx="58" cy="64" r="2.5" fill="#dcbc7c"/>
        </svg>
        """;
}
