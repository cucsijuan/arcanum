// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Career;
using Arcanum.Data.CardData;
using Arcanum.UI.Board;
using Arcanum.UI.Menu;
using Godot;

namespace Arcanum.UI.Career;

/// <summary>
/// The online singles market (see <see cref="CareerMart"/>), the computer's second website: a search over the day's
/// listings, as many cards as fit on the screen a page, and a card's page with its sellers.
/// </summary>
public partial class CareerScreen
{
    private enum Site { Mail, Store, Mart }

    private static readonly Color MartBlue = new("1457b8");
    private static readonly Color MartNavy = new("0b2a5b");
    private static readonly Color MartPage = new("f5f8fc");

    private Site _site = Site.Store;
    private bool _martPreferredBuy;
    private string _martQuery = "";
    private int _martPageIndex;
    private (string Key, bool Foil)? _martCard; // the card's page open, or null for the results
    private (string Query, int Day, List<(MartPrinting Printing, bool Foil)> Found, IReadOnlyList<string> Warnings)? _martFound;

    /// <summary>The browser's tabs under its title bar: the mailbox, the store's website and the market.</summary>
    private Control BrowserTabs()
    {
        var bar = new PanelContainer();
        bar.AddThemeStyleboxOverride("panel", CareerStyle.Box(CareerStyle.Chrome, null, 0, 0, 4));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        // The store's tab has the short name ("Corner Cards" of "Corner Cards & Games"), leaving room for its icon.
        string store = World.Content.StoreName.Split(" & ")[0];
        int unread = UnreadMail();
        var mail = World.Content.Mail.Service + (unread > 0 ? $" ({unread})" : "");
        foreach (var (site, text) in new[] { (Site.Mail, mail), (Site.Store, store), (Site.Mart, World.Content.Mart.Name) })
        {
            if (site == Site.Mart && (!Career.HasCareer || !CareerMart.Open(World, CareerRules.DayOf(Career.Now)))) continue;
            bool current = site == _site;
            var tab = new Button { Text = text, FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand, ClipText = true };
            tab.CustomMinimumSize = new Vector2(230, 0);
            tab.AddThemeFontSizeOverride("font_size", 18);
            tab.AddThemeConstantOverride("h_separation", 10);
            tab.Alignment = HorizontalAlignment.Left;
            var face = CareerStyle.Box(current ? CareerStyle.Page : CareerStyle.Chrome.Darkened(0.08f), CareerStyle.InkDim, 1, 6, 6);
            face.CornerRadiusBottomLeft = face.CornerRadiusBottomRight = 0;
            face.ContentMarginLeft = 14;
            face.ContentMarginRight = 14;
            foreach (var name in new[] { "normal", "hover", "pressed", "focus" }) tab.AddThemeStyleboxOverride(name, face);
            foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
                tab.AddThemeColorOverride(name, current ? CareerStyle.Ink : CareerStyle.InkDim);
            tab.Icon = Icon(site switch { Site.Mart => MartLogoSvg, Site.Mail => MailIconSvg, _ => StoreIconSvg }, 30);
            tab.Pressed += () =>
            {
                if (site == Site.Mail && _site == Site.Mail) _mailOpen = null; // the mailbox's tab goes back to the inbox
                _site = site;
                ShowWebPage();
            };
            _marks["tab:" + site.ToString().ToLowerInvariant()] = tab;
            row.AddChild(tab);
        }
        bar.AddChild(row);
        return bar;
    }

    /// <summary>The market's site in the browser's window.</summary>
    private void MartSite()
    {
        var page = WebPageBox(MartPage, 14);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 10);
        page.AddChild(body);

        // Header: the logo and the name on the site's blue.
        var header = new PanelContainer();
        header.AddThemeStyleboxOverride("panel", CareerStyle.Box(MartNavy, null, 0, 8, 8));
        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 12);
        top.AddChild(new TextureRect { Texture = Icon(MartLogoSvg, 52), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(52, 52) });
        var name = CareerStyle.Text(World.Content.Mart.Name, 36, Colors.White);
        name.VerticalAlignment = VerticalAlignment.Center;
        top.AddChild(name);
        var motto = CareerStyle.Text("Singles from every set, from players everywhere", 16, new Color("a9c6f2"));
        motto.VerticalAlignment = VerticalAlignment.Center;
        motto.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        motto.ClipText = true;
        top.AddChild(motto);
        top.AddChild(CareerStyle.Text($"You have {CareerRules.Money(State.Cash)}", 18, Colors.White));
        header.AddChild(top);
        body.AddChild(header);

        var day = CareerRules.DayOf(Career.Now);
        if (_martCard is { } open && World.Mart.Find(open.Key.Split('|')[0], open.Key.Split('|')[1]) is { } printing)
        {
            MartCardPage(body, printing, open.Foil, day);
            return;
        }
        _martCard = null;
        MartResults(body, day);
    }

    private void MartResults(VBoxContainer body, DateOnly day)
    {
        // The search: the deck builder's (names, t:, o:, s:, r>=rare, is:foil...).
        var search = new HBoxContainer();
        search.AddThemeConstantOverride("separation", 8);
        var box = new LineEdit { Text = _martQuery, PlaceholderText = "Search cards…  (t:dragon  r>=rare  s:woe  is:foil)", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeFontSizeOverride("font_size", 18);
        void Go(string text)
        {
            _martQuery = text.Trim();
            _martPageIndex = 0;
            ShowWebPage();
        }
        box.TextSubmitted += Go;
        search.AddChild(box);
        var go = CareerStyle.Button("Search", () => Go(box.Text), 18, primary: true);
        search.AddChild(go);
        body.AddChild(search);

        // Searches a click away (a controller has no keyboard to type one).
        var quick = new HFlowContainer();
        quick.AddThemeConstantOverride("h_separation", 16);
        quick.AddChild(CareerStyle.Text("Browse:", 16, CareerStyle.InkDim));
        var featured = World.FeaturedSet(day);
        foreach (var (text, query) in new[] { ("Everything", ""), ("Rares and mythics", "r>=rare"), ("Mythics", "r:mythic"), ("Foils", "is:foil"),
                     ($"This week's set ({featured.ToUpperInvariant()})", $"s:{featured}") })
        {
            var link = CareerStyle.LinkButton(text, query == _martQuery, 16);
            link.Pressed += () => Go(query);
            quick.AddChild(link);
        }
        body.AddChild(quick);

        var (found, warnings) = MartSearch(day);
        CardSearchBox.Show(box, Cards.Filter(_martQuery));
        if (warnings.Count > 0) body.AddChild(CareerStyle.Text(string.Join(" ", warnings), 16, CareerStyle.Bad, wrap: true));

        // As many cards a page as the screen holds.
        // (the screen may not be laid out yet when the computer opens: then the casing's size less its bezel)
        var screen = _web is { Size.X: > 200 } web ? web.Size : _casing is { } casing ? casing.Size - new Vector2(84, 126) : new Vector2(1000, 700);
        const float cellW = 128, cellH = 153 + 58, gap = 12;
        int columns = Math.Max(1, (int)((screen.X - 40 + gap) / (cellW + gap)));
        int rows = Math.Max(1, (int)((screen.Y - 330 + gap) / (cellH + gap)));
        int perPage = columns * rows;
        int pages = Math.Max(1, (found.Count + perPage - 1) / perPage);
        _martPageIndex = Math.Clamp(_martPageIndex, 0, pages - 1);

        var summary = new HBoxContainer();
        var count = CareerStyle.Text(found.Count == 0 ? (_martQuery.Length == 0 ? "Nothing is listed today." : "No listing matches.")
            : $"{found.Count:N0} listings{(_martQuery.Length > 0 ? $" for \"{_martQuery}\"" : " today")}", 18, CareerStyle.InkDim);
        count.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        summary.AddChild(count);
        var prev = CareerStyle.LinkButton("< Previous", false, 18);
        prev.Disabled = _martPageIndex == 0;
        prev.Pressed += () => { _martPageIndex--; ShowWebPage(); };
        summary.AddChild(prev);
        summary.AddChild(CareerStyle.Text($"Page {_martPageIndex + 1} of {pages}", 18, CareerStyle.Ink));
        var next = CareerStyle.LinkButton("Next >", false, 18);
        next.Disabled = _martPageIndex >= pages - 1;
        next.Pressed += () => { _martPageIndex++; ShowWebPage(); };
        summary.AddChild(next);
        body.AddChild(summary);

        var grid = new GridContainer { Columns = columns };
        grid.AddThemeConstantOverride("h_separation", (int)gap);
        grid.AddThemeConstantOverride("v_separation", (int)gap);
        foreach (var (printing, foil) in found.Skip(_martPageIndex * perPage).Take(perPage))
        {
            if (CareerMart.Listing(State, World, printing, foil, day) is not { } listing) continue;
            var cell = new VBoxContainer { CustomMinimumSize = new Vector2(cellW, 0) };
            cell.AddThemeConstantOverride("separation", 2);
            var card = SmallCard(listing.Card);
            void Open()
            {
                _martCard = (printing.Key, foil);
                ShowWebPage();
            }
            card.GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) Open(); };
            card.MouseDefaultCursorShape = CursorShape.PointingHand;
            cell.AddChild(card);
            var label = CareerStyle.Text($"{printing.Set} #{printing.Number}{(foil ? " · Foil" : "")}", 14, CareerStyle.InkDim);
            label.ClipText = true;
            label.CustomMinimumSize = new Vector2(cellW, 0);
            cell.AddChild(label);
            var open = CareerStyle.Button($"from {CareerRules.Money(listing.Sellers[0].Price)}", Open, 16);
            if (grid.GetChildCount() == 0) PadFocus.Prefer(open);
            open.TooltipText = $"{printing.Name}: {listing.Sellers.Count} seller{(listing.Sellers.Count == 1 ? "" : "s")}";
            cell.AddChild(open);
            grid.AddChild(cell);
        }
        body.AddChild(grid);
    }

    /// <summary>The day's listings the search finds, by name (worked out once per search and day).</summary>
    private (List<(MartPrinting Printing, bool Foil)> Found, IReadOnlyList<string> Warnings) MartSearch(DateOnly day)
    {
        if (_martFound is { } kept && kept.Query == _martQuery && kept.Day == day.DayNumber) return (kept.Found, kept.Warnings);
        var filter = Cards.Filter(_martQuery);
        var found = new List<(MartPrinting, bool)>();
        foreach (var (printing, foil) in CareerMart.Listed(State, World, day))
        {
            if (_martQuery.Length == 0) { found.Add((printing, foil)); continue; }
            if (Cards.Find(printing.Name) is { } entry && filter.Matches(entry, printing.Set, printing.Number, foil)) found.Add((printing, foil));
        }
        found.Sort((a, b) =>
        {
            int byName = string.Compare(a.Item1.Name, b.Item1.Name, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : a.Item2.CompareTo(b.Item2);
        });
        _martFound = (_martQuery, day.DayNumber, found, filter.Warnings);
        return (found, filter.Warnings);
    }

    /// <summary>A card's page: the card large, what it is, and its sellers with a Buy button each.</summary>
    private void MartCardPage(VBoxContainer body, MartPrinting printing, bool foil, DateOnly day)
    {
        var back = CareerStyle.LinkButton("< Back to the results", false, 18);
        PadFocus.Prefer(back);
        back.Pressed += () => { _martCard = null; ShowWebPage(); };
        back.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        body.AddChild(back);
        var listing = CareerMart.Listing(State, World, printing, foil, day);
        _martPreferredBuy = false;
        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 24);
        body.AddChild(row);

        var size = new Vector2(250, 349);
        var holder = new Control { CustomMinimumSize = size };
        var node = new CardNode { Size = size, SharpImage = true, ShowsOtherFace = true };
        node.Setup(ViewOf(DefinitionOf(printing.Card(foil))), showCostPips: false);
        holder.AddChild(node);
        row.AddChild(holder);

        var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        info.AddThemeConstantOverride("separation", 8);
        row.AddChild(info);
        info.AddChild(CareerStyle.Text(printing.Name, 30, CareerStyle.Ink, wrap: true));
        string setName = Cards.FindSet(printing.Set)?.Name ?? World.SetName(printing.Set);
        var tags = new List<string> { $"{setName} ({printing.Set}) #{printing.Number}", Capitalized(printing.Rarity) };
        if (printing.Special) tags.Add("Special art");
        if (foil) tags.Add("Foil");
        info.AddChild(CareerStyle.Text(string.Join(" · ", tags), 18, CareerStyle.InkDim, wrap: true));
        int owned = State.Owned(printing.Card(foil));
        if (owned > 0) info.AddChild(CareerStyle.Text($"You have {owned} of this printing.", 16, CareerStyle.Good));

        if (listing is null)
        {
            info.AddChild(CareerStyle.Text("Nobody sells it today. Listings change every day.", 20, CareerStyle.Bad, wrap: true));
            return;
        }
        info.AddChild(new HSeparator());
        info.AddChild(CareerStyle.Text("Sellers", 22, MartNavy));
        foreach (var seller in listing.Sellers)
        {
            int left = CareerMart.CopiesLeft(State, listing, seller, day);
            var line = new HBoxContainer();
            line.AddThemeConstantOverride("separation", 12);
            var who = CareerStyle.Text(seller.Name, 20, CareerStyle.Ink);
            who.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            who.ClipText = true;
            line.AddChild(who);
            line.AddChild(CareerStyle.Text(left == 0 ? "sold out" : $"{left} available", 18, left == 0 ? CareerStyle.InkDim : CareerStyle.Good));
            var price = CareerStyle.Text(CareerRules.Money(seller.Price), 22, MartBlue);
            price.CustomMinimumSize = new Vector2(110, 0);
            price.HorizontalAlignment = HorizontalAlignment.Right;
            line.AddChild(price);
            var buy = CareerStyle.Button("Buy", () =>
            {
                Try(() =>
                {
                    Career.Do(new BuyFromMart(Career.Now, listing.Card.ToString(), seller.Index));
                    MenuKit.Toast(this, $"{printing.Name} is yours, from {seller.Name}.");
                });
                ShowWebPage();
            }, 18, primary: true);
            buy.Disabled = left == 0 || State.Cash < seller.Price;
            if (!buy.Disabled && !_martPreferredBuy) { PadFocus.Prefer(buy); _martPreferredBuy = true; }
            line.AddChild(buy);
            info.AddChild(line);
        }
        info.AddChild(CareerStyle.Text("Cards bought here go straight into your collection.", 16, CareerStyle.InkDim, wrap: true));
    }

    private static string Capitalized(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static readonly Dictionary<(string, int), ImageTexture> Icons = new();

    /// <summary>An icon drawn from its SVG at a size (in pixels), kept once made.</summary>
    private static ImageTexture Icon(string svg, int size)
    {
        if (Icons.TryGetValue((svg, size), out var kept)) return kept;
        var image = new Image();
        image.LoadSvgFromString(svg, size / 100f);
        return Icons[(svg, size)] = ImageTexture.CreateFromImage(image);
    }

    /// <summary>The market's logo: two arrows chasing each other round a circle, one white and one blue, on navy.</summary>
    private const string MartLogoSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">
          <circle cx="50" cy="50" r="48" fill="#0b2a5b"/>
          <circle cx="50" cy="50" r="45" fill="none" stroke="#1457b8" stroke-width="3"/>
          <path d="M23.69,59.58 A28,28 0 0,1 71.45,32.0" fill="none" stroke="#ffffff" stroke-width="11"/>
          <polygon points="80.64,24.29 62.26,39.71 77.39,44.18" fill="#ffffff"/>
          <path d="M76.31,40.42 A28,28 0 0,1 28.55,68.0" fill="none" stroke="#4fa3ff" stroke-width="11"/>
          <polygon points="19.36,75.71 37.74,60.29 22.61,55.82" fill="#4fa3ff"/>
        </svg>
        """;

    /// <summary>The store's icon: a little shop with a striped awning, on the store's brown.</summary>
    private const string StoreIconSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">
          <circle cx="50" cy="50" r="48" fill="#6b4a2b"/>
          <rect x="24" y="42" width="52" height="38" fill="#f1e6cc"/>
          <rect x="28" y="52" width="13" height="11" fill="#8fc3e8"/>
          <rect x="59" y="52" width="13" height="11" fill="#8fc3e8"/>
          <rect x="44" y="54" width="12" height="26" fill="#3d2a18"/>
          <rect x="18" y="22" width="64" height="6" fill="#3d2a18"/>
          <rect x="20" y="28" width="12" height="14" fill="#c0392b"/>
          <rect x="32" y="28" width="12" height="14" fill="#f4f1ea"/>
          <rect x="44" y="28" width="12" height="14" fill="#c0392b"/>
          <rect x="56" y="28" width="12" height="14" fill="#f4f1ea"/>
          <rect x="68" y="28" width="12" height="14" fill="#c0392b"/>
          <circle cx="26" cy="42" r="6" fill="#c0392b"/>
          <circle cx="38" cy="42" r="6" fill="#f4f1ea"/>
          <circle cx="50" cy="42" r="6" fill="#c0392b"/>
          <circle cx="62" cy="42" r="6" fill="#f4f1ea"/>
          <circle cx="74" cy="42" r="6" fill="#c0392b"/>
          <rect x="18" y="80" width="64" height="4" fill="#3d2a18"/>
        </svg>
        """;
}
