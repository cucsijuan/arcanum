// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;

namespace Arcanum.Games.Cards;

/// <summary>
/// The card search language every card search box uses: loose words search names; keyword terms (<c>s:abc</c>,
/// <c>r&gt;=rare</c>, <c>is:foil</c>, <c>usd&lt;1</c>...) search the rest, with the ones a game brings about its own facts
/// (<see cref="ICardSearchLanguage"/>). Terms are all required; <c>or</c> between them and parentheses group them, a leading
/// <c>-</c> negates one, <c>!name</c> is an exact name and <c>/.../</c> a regular expression (names and the game's texts).
/// Terms the game has no data for (artists, prices...) or doesn't know are ignored, with a warning.
/// </summary>
public static class CardSearch
{
    /// <summary>Reads a search; <paramref name="findSet"/> gives set release dates (<c>date&gt;fdn</c>).</summary>
    /// <param name="game">The terms of the game whose cards are searched.</param>
    /// <param name="extra">Number terms a screen adds (a career's prices and copies), by keyword.</param>
    /// <param name="vocabulary">The curated tags and promo kinds behind <c>is:</c> values (none: only what the cards themselves say).</param>
    public static CardFilter Parse(string text, ICardSearchLanguage game, Func<string, SetInfo?>? findSet = null, SearchTerms? extra = null, SearchVocabulary? vocabulary = null)
    {
        var parser = new Parser(Lex(text ?? ""), findSet, extra, vocabulary ?? SearchVocabulary.None, game);
        var root = parser.ParseAll();
        return new CardFilter(root, game, parser.Warnings, parser.Order, parser.Descending);
    }

    // ---------------------------------------------------------------- tokens

    private abstract record Token;
    private sealed record Open : Token;
    private sealed record Close : Token;
    private sealed record OrWord : Token;
    private sealed record Negate : Token;
    private sealed record Word(string Text) : Token;

    private static List<Token> Lex(string text)
    {
        var tokens = new List<Token>();
        int i = 0;
        while (i < text.Length)
        {
            char ch = text[i];
            if (char.IsWhiteSpace(ch)) { i++; continue; }
            if (ch == '(') { tokens.Add(new Open()); i++; continue; }
            if (ch == ')') { tokens.Add(new Close()); i++; continue; }
            if (ch == '-' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]))
            {
                tokens.Add(new Negate());
                i++;
                continue;
            }
            int start = i;
            char? quote = null; // inside "..." or /.../
            while (i < text.Length)
            {
                char c = text[i];
                if (quote is { } q)
                {
                    if (c == '\\' && q == '/' && i + 1 < text.Length) { i += 2; continue; }
                    if (c == q) quote = null;
                    i++;
                    continue;
                }
                if (char.IsWhiteSpace(c) || c == ')' || (c == '(' && i > start)) break;
                if (c == '"') quote = '"';
                // A regular expression starts right after a keyword's operator: t:/.../
                else if (c == '/' && i > start && ":=<>".Contains(text[i - 1])) quote = '/';
                i++;
            }
            var word = text[start..i];
            tokens.Add(word.Equals("or", StringComparison.OrdinalIgnoreCase) ? new OrWord() : new Word(word));
        }
        return tokens;
    }

    // ---------------------------------------------------------------- parsing

    private sealed class Parser(List<Token> tokens, Func<string, SetInfo?>? findSet, SearchTerms? extra, SearchVocabulary vocabulary, ICardSearchLanguage game)
    {
        private int _at;
        public List<string> Warnings { get; } = new();
        public string? Order { get; private set; }
        public bool Descending { get; private set; }

        public CardTerm ParseAll()
        {
            var node = ParseOr();
            while (_at < tokens.Count) // a stray ")": skip it and go on
            {
                _at++;
                Warnings.Add("An unmatched \")\" was ignored.");
                node = CardTerm.All(new[] { node, ParseOr() });
            }
            return node;
        }

        private CardTerm ParseOr()
        {
            var options = new List<CardTerm> { ParseAnd() };
            while (_at < tokens.Count && tokens[_at] is OrWord)
            {
                _at++;
                options.Add(ParseAnd());
            }
            return options.Count == 1 ? options[0] : CardTerm.Any(options);
        }

        private CardTerm ParseAnd()
        {
            var terms = new List<CardTerm>();
            while (_at < tokens.Count && tokens[_at] is not (OrWord or Close))
                terms.Add(ParseUnary());
            return terms.Count == 1 ? terms[0] : CardTerm.All(terms);
        }

        private CardTerm ParseUnary()
        {
            var token = tokens[_at++];
            switch (token)
            {
                case Negate:
                    return _at < tokens.Count && tokens[_at] is not (OrWord or Close) ? CardTerm.Not(ParseUnary()) : CardTerm.True;
                case Open:
                    var inner = ParseOr();
                    if (_at < tokens.Count && tokens[_at] is Close) _at++;
                    else Warnings.Add("A \"(\" was never closed.");
                    return inner;
                case Word word:
                    return Term(word.Text);
                default:
                    return CardTerm.True;
            }
        }

        private static readonly Regex KeywordTerm = new(@"^([a-zA-Z]+)(!=|<=|>=|:|=|<|>)(.*)$", RegexOptions.Compiled);

        private CardTerm Term(string text)
        {
            if (text.StartsWith('!') && text.Length > 1)
            {
                string exact = CardTerm.Unquote(text[1..]);
                return CardTerm.Is(c => c.Card.SearchNames.Any(n => n.Equals(exact, StringComparison.OrdinalIgnoreCase)));
            }
            var m = KeywordTerm.Match(text);
            if (!m.Success)
            {
                string loose = CardTerm.Unquote(text);
                return CardTerm.Is(c => c.Card.SearchNames.Any(n => CardTerm.Has(n, loose)));
            }
            string key = m.Groups[1].Value.ToLowerInvariant(), op = m.Groups[2].Value, value = m.Groups[3].Value;
            try
            {
                return Keyword(key, op, value) ?? Ignore($"\"{key}\" isn't a search keyword the game knows: {text} was ignored.");
            }
            catch (SearchTermException e)
            {
                return Ignore($"{text} was ignored: {e.Message}");
            }
        }

        private CardTerm Ignore(string warning)
        {
            Warnings.Add(warning);
            return CardTerm.True;
        }

        private CardTerm? Keyword(string key, string op, string raw)
        {
            string value = CardTerm.Unquote(raw);
            string lower = value.ToLowerInvariant();
            if (extra?.Numbers.GetValueOrDefault(key) is { } number)
            {
                if (!double.TryParse(value.TrimStart('$'), NumberStyles.Float, CultureInfo.InvariantCulture, out double wanted))
                    throw new SearchTermException($"\"{value}\" isn't a number.");
                return CardTerm.Is(c => number(c.Card, c.Printing, c.Item) is not { } have || CardTerm.Compare(have, op, wanted), printing: true);
            }
            if (game.Keyword(key, op, raw) is { } own) return own;
            switch (key)
            {
                case "name" or "n":
                    return CardTerm.Text(raw, c => c.SearchNames);
                case "is":
                    return IsTerm(lower);
                case "not":
                    return CardTerm.Not(IsTerm(lower));

                case "r" or "rarity":
                    return RarityTerm(op, lower);
                case "s" or "e" or "set" or "edition":
                    return CardTerm.Is(c => c.Printing is { } p && p.Set.Equals(value, StringComparison.OrdinalIgnoreCase), printing: true);
                case "cn" or "number":
                    return CollectorNumberTerm(op, value);
                case "st" or "settype":
                    return CardTerm.Is(c => c.Printing is { } p && SetTypeIs(p, lower), printing: true);
                case "in":
                    return InTerm(lower);
                case "f" or "format" or "legal":
                    return CardTerm.Is(c => c.Info.Legalities.TryGetValue(lower, out var s) && s is "legal" or "restricted");
                case "banned":
                    return CardTerm.Is(c => c.Info.Legalities.TryGetValue(lower, out var s) && s == "banned");
                case "restricted":
                    return CardTerm.Is(c => c.Info.Legalities.TryGetValue(lower, out var s) && s == "restricted");
                case "game":
                    return lower == "paper" ? CardTerm.True : CardTerm.False;
                case "lang" or "language":
                    return lower is "en" or "english" or "any" ? CardTerm.True : CardTerm.False;

                case "year":
                    return DateTerm(op, value, yearOnly: true);
                case "date":
                    return DateTerm(op, value, yearOnly: false);
                case "prints" or "paperprints":
                    return CardTerm.Number(op, value, c => c.Info.Printings.Count, game.Numbers);
                case "sets" or "papersets":
                    return CardTerm.Number(op, value, c => c.Info.Printings.Select(p => p.Set.ToLowerInvariant()).Distinct().Count(), game.Numbers);
                case "illustrations":
                    return CardTerm.Number(op, value, c => c.Info.Printings.Select(p => p.Illustration).OfType<string>().Distinct().Count(), game.Numbers);

                case "order" or "sort":
                    if (!Orders.Contains(lower) && !game.Orders.ContainsKey(lower)) throw new SearchTermException($"the game can't sort by {lower}.");
                    Order = lower;
                    return CardTerm.True;
                case "direction" or "dir":
                    Descending = lower == "desc";
                    return CardTerm.True;
                case "unique" or "display" or "prefer" or "include":
                    return CardTerm.True; // how results are shown elsewhere: nothing to filter

                case "usd" or "eur":
                    return PriceTerm(op, value, euros: key == "eur");
                case "border":
                    return CardTerm.Is(c => c.Printing is { } p && p.Border.Equals(lower, StringComparison.OrdinalIgnoreCase), printing: true);
                case "frame":
                    // A frame edition ("frame:2015") or a frame effect ("frame:showcase").
                    return CardTerm.Is(c => c.Printing is { } p && (p.Frame.Equals(lower, StringComparison.OrdinalIgnoreCase)
                                                               || p.FrameEffects.Contains(lower, StringComparer.OrdinalIgnoreCase)), printing: true);

                case "a" or "artist" or "artists" or "ft" or "flavor" or "wm" or "watermark" or "stamp"
                    or "tix" or "cheapest" or "cube" or "otag" or "oracletag" or "function" or "atag" or "arttag"
                    or "art" or "edhrec" or "edhrecrank" or "b" or "block" or "g" or "group" or "new":
                    throw new SearchTermException($"the game has no data for {key}:.");
            }
            return null;
        }

        // ------------------------------------------------------------ is:

        /// <summary>
        /// An <c>is:</c> value: the source's curated tags first (exactly the cards or printings it tags), then what the card data
        /// says (layouts, frames, finishes, promo kinds). "promo_pack" is "promopack".
        /// </summary>
        private CardTerm IsTerm(string value)
        {
            var key = value.Replace("_", "");
            if (vocabulary.Tags is { } tags)
            {
                key = tags.Canonical(key);
                if (tags.Cards.TryGetValue(key, out var cards)) return CardTerm.Is(c => cards.Contains(c.Info.RulesId));
                if (tags.Printings.TryGetValue(key, out var printings)) return CardTerm.Is(c => c.Printing is { } p && printings.Contains(p.Id), printing: true);
                if (key == "default" && tags.Printings.TryGetValue("atypical", out var atypical))
                    return CardTerm.Is(c => c.Printing is { } p && !atypical.Contains(p.Id), printing: true);
            }
            if ((game.Is(key) ?? BuiltIn(key)) is { } known) return known;
            if (key == "ub") key = "universesbeyond";
            if (vocabulary.PromoTypes.Contains(key)) return CardTerm.Is(c => c.Printing is { } p && p.PromoTypes.Contains(key), printing: true);
            throw new SearchTermException(game.LacksData(key) ? $"the game has no data for is:{value} (the module's search tags)." : $"the game doesn't know is:{value}.");
        }

        private static CardTerm? BuiltIn(string value) => value switch
        {
            "foil" => CardTerm.Is(c => c.Foil ?? c.Printing is { Foil: true } or { FoilOnly: true }, printing: true),
            "nonfoil" => CardTerm.Is(c => c.Foil is { } f ? !f : c.Printing is { FoilOnly: false }, printing: true),
            "booster" => CardTerm.Is(c => c.Printing is { Booster: true }, printing: true),
            "promo" => CardTerm.Is(c => c.Printing is { } p && SetTypeIs(p, "promo"), printing: true),
            "funny" => CardTerm.Is(c => c.Printing is { } p && SetTypeIs(p, "funny"), printing: true),
            "reprint" => CardTerm.Is(c => c.Printing is { } p && c.Info.Printings.Any(o => string.CompareOrdinal(o.Released, p.Released) < 0), printing: true),
            "unique" => CardTerm.Is(c => c.Info.Printings.Select(p => p.Set.ToLowerInvariant()).Distinct().Count() <= 1),
            "digital" => CardTerm.False,
            "token" => CardTerm.Is(c => c.Info.IsToken),
            "firstprint" or "firstprinting" => CardTerm.Is(c => c.Printing is { } p && !c.Info.Printings.Any(o => string.CompareOrdinal(o.Released, p.Released) < 0), printing: true),
            "etched" => CardTerm.Is(c => c.Printing is { Etched: true }, printing: true),
            "glossy" => CardTerm.Is(c => c.Printing is { Glossy: true }, printing: true),
            "full" or "fullart" => CardTerm.Is(c => c.Printing is { FullArt: true }, printing: true),
            "textless" => CardTerm.Is(c => c.Printing is { Textless: true }, printing: true),
            "hires" => CardTerm.Is(c => c.Printing is { HighRes: true }, printing: true),
            "borderless" => CardTerm.Is(c => c.Printing is { Border: "borderless" }, printing: true),
            "showcase" or "colorshifted" or "tombstone" => FrameEffect(value),
            "extendedart" or "extended" => FrameEffect("extendedart"),
            "masterpiece" => CardTerm.Is(c => c.Printing is { } p && SetTypeIs(p, "masterpiece"), printing: true),
            "printedname" => CardTerm.Is(c => c.Printing is { PrintedName: not null }, printing: true),
            "flavorname" => CardTerm.Is(c => c.Printing is { FlavorName: not null }, printing: true),
            "supported" => CardTerm.Is(c => c.Card.IsSupported),
            "unsupported" => CardTerm.Is(c => !c.Card.IsSupported),
            _ => null,
        };

        private static CardTerm FrameEffect(string effect) =>
            CardTerm.Is(c => c.Printing is { } p && p.FrameEffects.Contains(effect, StringComparer.OrdinalIgnoreCase), printing: true);

        /// <summary>"usd>=2", "eur<0.5": a printing's price when the card data was downloaded (foil or not when known, else the cheaper).</summary>
        private static CardTerm PriceTerm(string op, string value, bool euros)
        {
            if (!double.TryParse(value.TrimStart('$', '€'), NumberStyles.Float, CultureInfo.InvariantCulture, out double wanted))
                throw new SearchTermException($"\"{value}\" isn't a price.");
            return CardTerm.Is(c => c.Printing is { } p && (euros ? p.Prices.EurFor(c.Foil) : p.Prices.UsdFor(c.Foil)) is { } have && CardTerm.Compare(have, op, wanted), printing: true);
        }

        // ------------------------------------------------------------ printings

        private Rarity? RarityOf(string value) => game.Rarities.FirstOrDefault(r => r.Id == value || r.Short == value);

        private CardTerm RarityTerm(string op, string value)
        {
            var wanted = RarityOf(value) ?? throw new SearchTermException($"\"{value}\" isn't a rarity.");
            if (op is ":" or "=") return CardTerm.IsPrinting(p => p.Rarity.Equals(wanted.Id, StringComparison.OrdinalIgnoreCase));
            if (op == "!=") return CardTerm.IsPrinting(p => !p.Rarity.Equals(wanted.Id, StringComparison.OrdinalIgnoreCase));
            if (!wanted.Ranked) throw new SearchTermException($"{wanted.Id} can't be compared.");
            var ranked = game.Rarities.Where(r => r.Ranked).Select(r => r.Id).ToList();
            int rank = ranked.IndexOf(wanted.Id);
            return CardTerm.IsPrinting(p => ranked.IndexOf(p.Rarity.ToLowerInvariant()) is var have and >= 0 && CardTerm.Compare(have, op, rank));
        }

        private static CardTerm CollectorNumberTerm(string op, string value)
        {
            if (op is ":" or "=") return CardTerm.Is(c => c.Printing is { } p && p.CollectorNumber.Equals(value, StringComparison.OrdinalIgnoreCase), printing: true);
            if (!int.TryParse(value, out int target)) throw new SearchTermException($"\"{value}\" isn't a number.");
            return CardTerm.Is(c => c.Printing is { } p && int.TryParse(new string(p.CollectorNumber.TakeWhile(char.IsDigit).ToArray()), out int n) && CardTerm.Compare(n, op, target), printing: true);
        }

        private static bool SetTypeIs(Printing p, string type) => p.SetType.Equals(type, StringComparison.OrdinalIgnoreCase);

        private CardTerm InTerm(string value)
        {
            if (value == "paper" || value is "en" or "english") return CardTerm.True;
            if (RarityOf(value) is { } rarity)
                return CardTerm.Is(c => c.Info.Printings.Any(p => p.Rarity.Equals(rarity.Id, StringComparison.OrdinalIgnoreCase)));
            return CardTerm.Is(c => c.Info.Printings.Any(p => p.Set.Equals(value, StringComparison.OrdinalIgnoreCase) || SetTypeIs(p, value)));
        }

        private CardTerm DateTerm(string op, string value, bool yearOnly)
        {
            string compare = op == ":" ? "=" : op;
            string lower = value.ToLowerInvariant();
            string date;
            if (lower is "now" or "today") date = DateTime.UtcNow.ToString("yyyy-MM-dd");
            else if (Regex.IsMatch(value, @"^\d{4}$")) date = value;
            else if (Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}$")) date = value;
            else if (findSet?.Invoke(value) is { Released.Length: > 0 } set) date = set.Released;
            else throw new SearchTermException($"\"{value}\" isn't a year, a date or a set code.");
            if (yearOnly || date.Length == 4)
            {
                int year = int.Parse(date[..4]);
                return CardTerm.Is(c => c.Printing is { Released.Length: >= 4 } p && CardTerm.Compare(int.Parse(p.Released[..4]), compare, year), printing: true);
            }
            return CardTerm.Is(c => c.Printing is { Released.Length: > 0 } p && CardTerm.Compare(string.CompareOrdinal(p.Released, date), compare, 0), printing: true);
        }
    }

    /// <summary>The orders every game has; a game adds its own (<see cref="ICardSearchLanguage.Orders"/>).</summary>
    private static readonly string[] Orders = { "name", "rarity", "set", "released", "usd", "eur" };
}

/// <summary>
/// Number terms a screen adds to the search language (<c>usd&gt;=2</c>, <c>qty&gt;1</c>): each keyword's value for a card,
/// its printing (null when unknown) and the item the screen searches (null: no value, the term finds the card).
/// </summary>
/// <param name="Help">The terms explained, a line for the search box's tooltip.</param>
public sealed record SearchTerms(IReadOnlyDictionary<string, Func<CardListing, Printing?, object?, double?>> Numbers, string Help);

/// <summary>A search read by <see cref="CardSearch.Parse"/>: which cards it finds, how to sort them and what was ignored.</summary>
public sealed class CardFilter
{
    private readonly CardTerm _root;
    private readonly ICardSearchLanguage _game;

    internal CardFilter(CardTerm root, ICardSearchLanguage game, IReadOnlyList<string> warnings, string? order, bool descending)
    {
        _root = root;
        _game = game;
        Warnings = warnings;
        Order = order;
        Descending = descending;
    }

    /// <summary>Terms that were ignored, and why.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>The order asked for (order:...), or null.</summary>
    public string? Order { get; }

    public bool Descending { get; }

    /// <summary>Whether the card has a printing the search finds (any printing, when the search doesn't ask about printings).</summary>
    public bool Matches(CardListing entry)
    {
        if (!_root.UsesPrinting || entry.Info.Printings.Count == 0) return _root.Eval(new SearchedCard(entry, null, null));
        return entry.Info.Printings.Any(p => _root.Eval(new SearchedCard(entry, p, null)));
    }

    /// <summary>Whether the search finds this printing of the card (null: the card's printing isn't known), foil or not when known.</summary>
    public bool Matches(CardListing entry, Printing? printing, bool? foil = null) =>
        printing is null && foil is null ? Matches(entry) : _root.Eval(new SearchedCard(entry, printing, foil));

    /// <summary>Whether a copy of the card (by set code and collector number, foil or not) is found.</summary>
    public bool Matches(CardListing entry, string set, string number, bool foil) =>
        Matches(entry, set.Length > 0 ? entry.Info.FindPrinting(set, number.Length > 0 ? number : null) : null, foil);

    /// <summary>
    /// Whether the search finds this printing of the card (foil or not, or either when null) and the screen's item, which
    /// the screen's own terms (<see cref="SearchTerms"/>) look at.
    /// </summary>
    public bool Matches(CardListing entry, Printing? printing, bool? foil, object item) =>
        _root.Eval(new SearchedCard(entry, printing, foil, item));

    /// <summary>The lowest price listed among a card's printings (foil or not), in euros or dollars; null when none is.</summary>
    public static double? CheapestPrice(CardListing entry, bool euros) =>
        entry.Info.Printings.Select(p => euros ? p.Prices.EurFor(null) : p.Prices.UsdFor(null)).Min();

    /// <summary>The cards in the order asked for (as they come when none was).</summary>
    public IEnumerable<T> Sort<T>(IEnumerable<T> cards) where T : CardListing
    {
        if (Order is null) return Descending ? cards.Reverse() : cards;
        if (Order is "usd" or "eur")
        {
            // By the cheapest printing; cards with no price listed come last either way.
            bool euros = Order == "eur";
            var priced = cards.Select(e => (Entry: e, Price: CheapestPrice(e, euros))).ToList();
            var withPrice = priced.Where(x => x.Price is not null);
            return (Descending ? withPrice.OrderByDescending(x => x.Price) : withPrice.OrderBy(x => x.Price))
                .ThenBy(x => x.Entry.Name, StringComparer.OrdinalIgnoreCase)
                .Concat(priced.Where(x => x.Price is null).OrderBy(x => x.Entry.Name, StringComparer.OrdinalIgnoreCase))
                .Select(x => x.Entry);
        }
        var ranked = _game.Rarities.Where(r => r.Ranked).Select(r => r.Id).ToList();
        Func<CardListing, IComparable> key = _game.Orders.GetValueOrDefault(Order) ?? (Order switch
        {
            "rarity" => e => ranked.IndexOf(Shown(e)?.Rarity ?? ""),
            "set" => e => Shown(e)?.Set ?? "",
            "released" => e => e.Info.Printings.FirstOrDefault()?.Released ?? "",
            _ => e => e.Name,
        });
        return (Descending ? cards.OrderByDescending(e => key(e)) : cards.OrderBy(e => key(e))).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The printing a card is shown with when none is chosen.</summary>
    private static Printing? Shown(CardListing card) => card.Info.DefaultPrinting ?? card.Info.Printings.LastOrDefault();
}
