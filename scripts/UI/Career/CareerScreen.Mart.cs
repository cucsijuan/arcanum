// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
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
    private enum Site { Mail, Store, Mart, Drops }

    private static readonly Color MartBlue = new("1457b8");
    private static readonly Color MartNavy = new("0b2a5b");
    private static readonly Color MartPage = new("f5f8fc");

    private Site _site = Site.Store;
    private bool _martPreferredBuy;
    private string _martQuery = "";
    private int _martPageIndex;
    private (string Key, bool Foil)? _martCard; // the card's page open, or null for the results
    private string? _martBooster; // a sealed booster's page open (its sealed key), or null
    private (string Query, int Day, List<(MartPrinting Printing, bool Foil)> Found, IReadOnlyList<string> Warnings)? _martFound;

    private const float TabWidth = 230;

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
        foreach (var (site, text) in new[] { (Site.Mail, mail), (Site.Store, store), (Site.Mart, World.Content.Mart.Name), (Site.Drops, World.Content.Drops.Name) })
        {
            if (site == Site.Mart && (!Career.HasCareer || !CareerMart.Open(World, CareerRules.DayOf(Career.Now)))) continue;
            if (site == Site.Drops && !DropsOpen) continue;
            bool current = site == _site;
            var tab = new Button { Text = text, FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand, ClipText = true };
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
            tab.Icon = Icon(site switch { Site.Mart => MartLogoSvg, Site.Mail => MailIconSvg, Site.Drops => DropIconSvg, _ => StoreIconSvg }, 30);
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
        // The tabs are TabWidth wide while they fit; on a narrow screen (a handheld) they share the bar instead of
        // pushing the page wider than the screen. Their size follows the bar's, which doesn't grow with them.
        var tabs = row.GetChildren().OfType<Button>().ToList();
        foreach (var tab in tabs) tab.CustomMinimumSize = Vector2.Zero;
        bar.Resized += () =>
        {
            float room = bar.Size.X - 8 - 6 * (tabs.Count - 1);
            float width = Math.Min(TabWidth, MathF.Floor(room / Math.Max(1, tabs.Count)));
            bool narrow = width < TabWidth;
            foreach (var tab in tabs)
            {
                tab.CustomMinimumSize = new Vector2(width, 0);
                // Narrow tabs: smaller text and padding, so the names still fit.
                tab.AddThemeFontSizeOverride("font_size", narrow ? 15 : 18);
                tab.AddThemeConstantOverride("h_separation", narrow ? 6 : 10);
                foreach (var name in new[] { "normal", "hover", "pressed", "focus" })
                    if (tab.GetThemeStylebox(name) is StyleBoxFlat face) face.ContentMarginLeft = face.ContentMarginRight = narrow ? 8 : 14;
            }
        };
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
        var motto = CareerStyle.Text(Loc.T("Singles from every set, from players everywhere"), 16, new Color("a9c6f2"));
        motto.VerticalAlignment = VerticalAlignment.Center;
        motto.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        motto.ClipText = true;
        top.AddChild(motto);
        top.AddChild(CareerStyle.Text(Loc.T($"You have {CareerRules.Money(State.Cash)}"), 18, Colors.White));
        header.AddChild(top);
        body.AddChild(header);

        var day = CareerRules.DayOf(Career.Now);
        if (_martBooster is { } sealedKey)
        {
            var (set, kind) = CareerRules.ParseSealed(sealedKey);
            MartBoosterPage(body, set, kind, day);
            return;
        }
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
        var box = new LineEdit { Text = _martQuery, PlaceholderText = Loc.T("Search cards…  (t:dragon  r>=rare  s:woe  is:foil  is:booster)"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeFontSizeOverride("font_size", 18);
        void Go(string text)
        {
            _martQuery = text.Trim();
            _martPageIndex = 0;
            ShowWebPage();
        }
        box.TextSubmitted += Go;
        search.AddChild(box);
        var go = CareerStyle.Button(Loc.T("Search"), () => Go(box.Text), 18, primary: true);
        search.AddChild(go);
        body.AddChild(search);

        // Searches a click away (a controller has no keyboard to type one).
        var quick = new HFlowContainer();
        quick.AddThemeConstantOverride("h_separation", 16);
        quick.AddChild(CareerStyle.Text(Loc.T("Browse:"), 16, CareerStyle.InkDim));
        var featured = World.FeaturedSet(day);
        bool boosters = CareerMart.SellableBoosters(World, day).Any();
        foreach (var (text, query) in new[] { (Loc.T("Everything"), ""), (Loc.T("Rares and mythics"), "r>=rare"), (Loc.T("Mythics"), "r:mythic"), (Loc.T("Foils"), "is:foil"),
                     (Loc.T("Boosters"), BoosterQuery), (Loc.T($"This week's set ({featured.ToUpperInvariant()})"), $"s:{featured}") })
        {
            if (query == BoosterQuery && !boosters) continue;
            var link = CareerStyle.LinkButton(text, query == _martQuery, 16);
            link.Pressed += () => Go(query);
            quick.AddChild(link);
        }
        body.AddChild(quick);

        var packs = MartBoosters(day);
        var (found, warnings) = _martQuery == BoosterQuery ? (new List<(MartPrinting, bool)>(), (IReadOnlyList<string>)Array.Empty<string>()) : MartSearch(day);
        CardSearchBox.Show(box, Cards.Filter(_martQuery == BoosterQuery ? "" : _martQuery));
        if (warnings.Count > 0) body.AddChild(CareerStyle.Text(string.Join(" ", warnings), 16, CareerStyle.Bad, wrap: true));

        // As many cards a page as the screen holds.
        // (the screen may not be laid out yet when the computer opens: then the casing's size less its bezel)
        var screen = _web is { Size.X: > 200 } web ? web.Size : _casing is { } casing ? casing.Size - new Vector2(84, 126) : new Vector2(1000, 700);
        const float cellW = 128, cellH = 153 + 58, gap = 12;
        int columns = Math.Max(1, (int)((screen.X - 40 + gap) / (cellW + gap)));
        int rows = Math.Max(1, (int)((screen.Y - 330 + gap) / (cellH + gap)));
        int perPage = columns * rows;
        int total = packs.Count + found.Count;
        int pages = Math.Max(1, (total + perPage - 1) / perPage);
        _martPageIndex = Math.Clamp(_martPageIndex, 0, pages - 1);

        var summary = new HBoxContainer();
        var count = CareerStyle.Text(total == 0 ? (_martQuery.Length == 0 ? Loc.T("Nothing is listed today.") : _martQuery == BoosterQuery ? Loc.T("No boosters are listed today.") : Loc.T("No listing matches."))
            : _martQuery == BoosterQuery ? Loc.N(total, $"{total} booster listed today", $"{total} boosters listed today")
            : _martQuery.Length > 0 ? Loc.T($"{total:N0} listings for \"{_martQuery}\"") : Loc.T($"{total:N0} listings today"), 18, CareerStyle.InkDim);
        count.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        summary.AddChild(count);
        var prev = CareerStyle.LinkButton(Loc.T("< Previous"), false, 18);
        prev.Disabled = _martPageIndex == 0;
        prev.Pressed += () => { _martPageIndex--; ShowWebPage(); };
        summary.AddChild(prev);
        summary.AddChild(CareerStyle.Text(Loc.T($"Page {_martPageIndex + 1} of {pages}"), 18, CareerStyle.Ink));
        var next = CareerStyle.LinkButton(Loc.T("Next >"), false, 18);
        next.Disabled = _martPageIndex >= pages - 1;
        next.Pressed += () => { _martPageIndex++; ShowWebPage(); };
        summary.AddChild(next);
        body.AddChild(summary);

        var grid = new GridContainer { Columns = columns };
        grid.AddThemeConstantOverride("h_separation", (int)gap);
        grid.AddThemeConstantOverride("v_separation", (int)gap);
        int skip = _martPageIndex * perPage;
        foreach (var pack in packs.Skip(skip).Take(perPage))
            grid.AddChild(MartBoosterCell(pack, cellW, grid.GetChildCount() == 0));
        foreach (var (printing, foil) in found.Skip(Math.Max(0, skip - packs.Count)).Take(perPage - grid.GetChildCount()))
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
            var open = CareerStyle.Button(Loc.T($"from {CareerRules.Money(listing.Sellers[0].Price)}"), Open, 16);
            if (grid.GetChildCount() == 0) PadFocus.Prefer(open);
            open.TooltipText = $"{printing.Name}: " + Loc.N(listing.Sellers.Count, $"{listing.Sellers.Count} seller", $"{listing.Sellers.Count} sellers");
            cell.AddChild(open);
            grid.AddChild(cell);
        }
        body.AddChild(grid);
        if (_martQuery == BoosterQuery)
            body.AddChild(CareerStyle.Text(Loc.T("Sealed boosters from sets out of Standard, a few on any day. Searching a set (s:mh2) shows its boosters first."), 16, CareerStyle.InkDim, wrap: true));
    }

    private const string BoosterQuery = "is:booster";

    /// <summary>
    /// The day's sealed booster listings the search shows ahead of the cards: all of them for "is:booster" or no search,
    /// a set's for a search of just "s:&lt;set&gt;", none otherwise.
    /// </summary>
    private List<MartBoosterListing> MartBoosters(DateOnly day)
    {
        var query = _martQuery.Trim();
        string? set = query.StartsWith("s:", StringComparison.OrdinalIgnoreCase) && !query.Contains(' ') ? query[2..] : null;
        if (query.Length > 0 && query != BoosterQuery && set is null) return new List<MartBoosterListing>();
        return CareerMart.BoosterListings(State, World, day).Where(b => set is null || b.Set.Equals(set, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>A booster's picture: its pack image (the kind's own, else the set's) fitted in a size.</summary>
    private Control PackPicture(string set, string? kind, Vector2 size)
    {
        var picture = new TextureRect
        {
            CustomMinimumSize = size, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Pass,
        };
        if (World.Sets.TryGetValue(set, out var definition) && (definition.BoosterOf(kind)?.PackImage ?? definition.PackImage) is { } url)
        {
            if (TrimmedPacks.TryGetValue(url, out var kept)) picture.Texture = kept;
            else
                CardImageCache.Request(CardImageCache.PictureKey(url), texture =>
                {
                    var trimmed = TrimmedPacks[url] = definition.BoosterOf(kind)?.PackFront is { } front && texture.GetImage() is { } photo
                        ? ImageTexture.CreateFromImage(PackFronts.Compose(photo, front)) : Trimmed(texture);
                    if (IsInstanceValid(picture)) picture.Texture = trimmed;
                });
        }
        return picture;
    }

    private static readonly Dictionary<string, Texture2D> TrimmedPacks = new();

    /// <summary>A pack photo without the white (or transparent) margin around the pack, so it sits on the page like the pack itself.</summary>
    private static Texture2D Trimmed(Texture2D texture)
    {
        var image = texture.GetImage();
        if (image is null) return texture;
        if (image.IsCompressed()) image.Decompress();
        int w = image.GetWidth(), h = image.GetHeight();
        bool Blank(int x, int y)
        {
            var c = image.GetPixel(x, y);
            return c.A < 0.1f || (c.R > 0.94f && c.G > 0.94f && c.B > 0.94f);
        }
        bool RowBlank(int y) { for (int x = 0; x < w; x += 2) if (!Blank(x, y)) return false; return true; }
        bool ColumnBlank(int x, int top, int bottom) { for (int y = top; y < bottom; y += 2) if (!Blank(x, y)) return false; return true; }
        int y0 = 0, y1 = h - 1;
        while (y0 < y1 && RowBlank(y0)) y0++;
        while (y1 > y0 && RowBlank(y1)) y1--;
        int x0 = 0, x1 = w - 1;
        while (x0 < x1 && ColumnBlank(x0, y0, y1)) x0++;
        while (x1 > x0 && ColumnBlank(x1, y0, y1)) x1--;
        if (x0 == 0 && y0 == 0 && x1 == w - 1 && y1 == h - 1 || x1 - x0 < 16 || y1 - y0 < 16) return texture;
        return ImageTexture.CreateFromImage(image.GetRegion(new Rect2I(x0, y0, x1 - x0 + 1, y1 - y0 + 1)));
    }

    /// <summary>A booster's kind as the grid shows it ("Play", "Collector"...).</summary>
    private string KindLabel(string set, string? kind)
    {
        string name = World.BoosterName(CareerRules.SealedKey(set, kind));
        string setName = World.SetName(set);
        string rest = name.StartsWith(setName, StringComparison.OrdinalIgnoreCase) ? name[setName.Length..].Trim() : name;
        return rest.EndsWith(" Booster") ? rest[..^8] : rest.Length == 0 ? Loc.T("Booster") : rest;
    }

    private Control MartBoosterCell(MartBoosterListing pack, float cellW, bool first)
    {
        var cell = new VBoxContainer { CustomMinimumSize = new Vector2(cellW, 0) };
        cell.AddThemeConstantOverride("separation", 2);
        void Open()
        {
            _martBooster = pack.Key;
            ShowWebPage();
        }
        var picture = PackPicture(pack.Set, pack.Kind, new Vector2(cellW, 153));
        picture.GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) Open(); };
        picture.MouseDefaultCursorShape = CursorShape.PointingHand;
        cell.AddChild(picture);
        var label = CareerStyle.Text($"{pack.Set.ToUpperInvariant()} · {KindLabel(pack.Set, pack.Kind)}", 14, CareerStyle.InkDim);
        label.ClipText = true;
        label.CustomMinimumSize = new Vector2(cellW, 0);
        cell.AddChild(label);
        var open = CareerStyle.Button(Loc.T($"from {CareerRules.Money(pack.Sellers[0].Price)}"), Open, 16);
        if (first) PadFocus.Prefer(open);
        open.TooltipText = $"{World.BoosterName(pack.Key)}: " + Loc.N(pack.Sellers.Count, $"{pack.Sellers.Count} seller", $"{pack.Sellers.Count} sellers");
        cell.AddChild(open);
        return cell;
    }

    /// <summary>A sealed booster's page: the pack large, what it is, and its sellers with where theirs came from.</summary>
    private void MartBoosterPage(VBoxContainer body, string set, string? kind, DateOnly day)
    {
        var back = CareerStyle.LinkButton(Loc.T("< Back to the results"), false, 18);
        PadFocus.Prefer(back);
        back.Pressed += () => { _martBooster = null; ShowWebPage(); };
        back.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        body.AddChild(back);
        var key = CareerRules.SealedKey(set, kind);
        var listing = CareerMart.BoosterListing(State, World, set, kind, day);
        _martPreferredBuy = false;
        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 24);
        body.AddChild(row);

        var holder = new PanelContainer { CustomMinimumSize = new Vector2(250, 349), SizeFlagsVertical = SizeFlags.ShrinkBegin };
        holder.AddThemeStyleboxOverride("panel", CareerStyle.Box(new Color("e7ebf1"), null, 0, 6, 8));
        holder.AddChild(PackPicture(set, kind, new Vector2(234, 333)));
        row.AddChild(holder);

        var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        info.AddThemeConstantOverride("separation", 8);
        row.AddChild(info);
        info.AddChild(CareerStyle.Text(World.BoosterName(key), 30, CareerStyle.Ink, wrap: true));
        var tags = new List<string> { Loc.T("Sealed booster"), $"{World.SetName(set)} ({set.ToUpperInvariant()})" };
        if (World.Sets.TryGetValue(set, out var definition) && DateOnly.TryParse(definition.Released, System.Globalization.CultureInfo.InvariantCulture, out var released))
            tags.Add(Loc.T($"released {released.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}"));
        info.AddChild(CareerStyle.Text(string.Join(" · ", tags), 18, CareerStyle.InkDim, wrap: true));
        int owned = State.Sealed.GetValueOrDefault(key);
        if (owned > 0) info.AddChild(CareerStyle.Text(Loc.T($"You have {owned} unopened."), 16, CareerStyle.Good));

        if (listing is null)
        {
            info.AddChild(CareerStyle.Text(Loc.T("Nobody sells it today. Listings change every day."), 20, CareerStyle.Bad, wrap: true));
            return;
        }
        info.AddChild(new HSeparator());
        info.AddChild(CareerStyle.Text(Loc.T("Sellers"), 22, MartNavy));
        foreach (var seller in listing.Sellers)
        {
            int left = CareerMart.CopiesLeft(State, listing, seller, day);
            var line = new HBoxContainer();
            line.AddThemeConstantOverride("separation", 12);
            var who = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            who.AddThemeConstantOverride("separation", 0);
            var name = CareerStyle.Text(seller.Name, 20, CareerStyle.Ink);
            name.ClipText = true;
            who.AddChild(name);
            if (seller.Story is { } story) who.AddChild(CareerStyle.Text($"\"{story}\"", 15, CareerStyle.InkDim, wrap: true));
            line.AddChild(who);
            var available = CareerStyle.Text(left == 0 ? Loc.T("sold out") : Loc.T($"{left} available"), 18, left == 0 ? CareerStyle.InkDim : CareerStyle.Good);
            available.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            line.AddChild(available);
            var price = CareerStyle.Text(CareerRules.Money(seller.Price), 22, MartBlue);
            price.CustomMinimumSize = new Vector2(110, 0);
            price.HorizontalAlignment = HorizontalAlignment.Right;
            price.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            line.AddChild(price);
            var buy = CareerStyle.Button(Loc.T("Buy"), () =>
            {
                Try(() =>
                {
                    Career.Do(new BuyMartBooster(Career.Now, listing.Set, listing.Kind, seller.Index));
                    MenuKit.Toast(this, Loc.T($"A {World.BoosterName(key)} is yours, from {seller.Name}."));
                });
                ShowWebPage();
            }, 18, primary: true);
            buy.Disabled = left == 0 || State.Cash < seller.Price;
            buy.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            if (!buy.Disabled && !_martPreferredBuy) { PadFocus.Prefer(buy); _martPreferredBuy = true; }
            line.AddChild(buy);
            info.AddChild(line);
        }
        info.AddChild(CareerStyle.Text(Loc.T("Boosters bought here go to your sealed products, ready to open in the store's boosters note."), 16, CareerStyle.InkDim, wrap: true));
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
        var back = CareerStyle.LinkButton(Loc.T("< Back to the results"), false, 18);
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
        if (printing.Special) tags.Add(Loc.T("Special art"));
        if (foil) tags.Add(Loc.T("Foil"));
        info.AddChild(CareerStyle.Text(string.Join(" · ", tags), 18, CareerStyle.InkDim, wrap: true));
        int owned = State.Owned(printing.Card(foil));
        if (owned > 0) info.AddChild(CareerStyle.Text(Loc.T($"You have {owned} of this printing."), 16, CareerStyle.Good));

        if (listing is null)
        {
            info.AddChild(CareerStyle.Text(Loc.T("Nobody sells it today. Listings change every day."), 20, CareerStyle.Bad, wrap: true));
            return;
        }
        info.AddChild(new HSeparator());
        info.AddChild(CareerStyle.Text(Loc.T("Sellers"), 22, MartNavy));
        foreach (var seller in listing.Sellers)
        {
            int left = CareerMart.CopiesLeft(State, listing, seller, day);
            var line = new HBoxContainer();
            line.AddThemeConstantOverride("separation", 12);
            var who = CareerStyle.Text(seller.Name, 20, CareerStyle.Ink);
            who.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            who.ClipText = true;
            line.AddChild(who);
            line.AddChild(CareerStyle.Text(left == 0 ? Loc.T("sold out") : Loc.T($"{left} available"), 18, left == 0 ? CareerStyle.InkDim : CareerStyle.Good));
            var price = CareerStyle.Text(CareerRules.Money(seller.Price), 22, MartBlue);
            price.CustomMinimumSize = new Vector2(110, 0);
            price.HorizontalAlignment = HorizontalAlignment.Right;
            line.AddChild(price);
            var buy = CareerStyle.Button(Loc.T("Buy"), () =>
            {
                Try(() =>
                {
                    Career.Do(new BuyFromMart(Career.Now, listing.Card.ToString(), seller.Index));
                    MenuKit.Toast(this, Loc.T($"{printing.Name} is yours, from {seller.Name}."));
                });
                ShowWebPage();
            }, 18, primary: true);
            buy.Disabled = left == 0 || State.Cash < seller.Price;
            if (!buy.Disabled && !_martPreferredBuy) { PadFocus.Prefer(buy); _martPreferredBuy = true; }
            line.AddChild(buy);
            info.AddChild(line);
        }
        info.AddChild(CareerStyle.Text(Loc.T("Cards bought here go straight into your collection."), 16, CareerStyle.InkDim, wrap: true));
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
