// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;

namespace Arcanum.Data.Career;

/// <summary>
/// A content module's career settings (career/career.json): the store, prices, how a career starts, daily matches,
/// the weekly featured sets and the store's regulars. Money is in cents.
/// </summary>
public sealed record CareerContent
{
    /// <summary>The store the career happens in.</summary>
    public string StoreName { get; init; } = "The card shop";

    public int BoosterPrice { get; init; } = 450;

    /// <summary>The prices of the sets' other boosters by kind (set, collector...); a kind without a price isn't sold.</summary>
    public IReadOnlyDictionary<string, int> BoosterPrices { get; init; } = new Dictionary<string, int> { ["set"] = 600, ["collector"] = 2500 };

    /// <summary>
    /// From this day the store sells only the boosters of its sets in the rotating format (the market catalog's
    /// <see cref="MartCatalog.Standard"/>) and of the week's featured set; the online market lists the others now and
    /// then (<see cref="CareerMart.BoosterListings"/>). Null: the store sells every set's boosters.
    /// </summary>
    public DateOnly? StandardBoostersSince { get; init; }

    /// <summary>How the store got the week's featured set when it is out of the rotating format (one picked each week; "{set}" is filled in).</summary>
    public IReadOnlyList<ShipmentSpec> Shipments { get; init; } = Array.Empty<ShipmentSpec>();

    /// <summary>Default price of a preconstructed deck (a <see cref="PreconSpec"/> can set its own).</summary>
    public int PreconPrice { get; init; } = 2000;

    /// <summary>
    /// The playmats the store sells, by id (the game's built-in playmats: grid, slate, felt, ocean, crimson, nebula and the
    /// picture playmats), and their prices. A career starts without one; the regulars and visitors each play on one of them.
    /// </summary>
    public IReadOnlyDictionary<string, int> Playmats { get; init; } = new Dictionary<string, int>
    {
        ["grid"] = 1500, ["slate"] = 1500, ["felt"] = 1500, ["ocean"] = 1500, ["crimson"] = 1500, ["nebula"] = 1800,
        ["white-dragon"] = 2000, ["blue-dragon"] = 2000, ["black-dragon"] = 2000, ["red-dragon"] = 2000, ["green-dragon"] = 2000,
        ["dark-lord"] = 2000, ["dwarves"] = 2000, ["elves"] = 2000, ["humans"] = 2000, ["riders"] = 2000,
    };

    /// <summary>A traditional foil's value as a multiple of the card's.</summary>
    public double FoilMultiplier { get; init; } = 2;

    /// <summary>A surge foil's value as a multiple of the card's.</summary>
    public double SurgeMultiplier { get; init; } = 4;

    /// <summary>A foil-etched card's value as a multiple of the card's.</summary>
    public double EtchedMultiplier { get; init; } = 2;

    /// <summary>The value of a foil with a special treatment (fracture, ripple, galaxy, ...) as a multiple of the card's.</summary>
    public double SpecialFoilMultiplier { get; init; } = 4;

    /// <summary>What the store pays for a card, as a fraction of its value.</summary>
    public double SellRate { get; init; } = 0.5;

    /// <summary>A card's value by rarity (common, uncommon, rare, mythic, special...); basic lands are worth nothing.</summary>
    public IReadOnlyDictionary<string, int> Values { get; init; } = new Dictionary<string, int>
    {
        ["common"] = 10, ["uncommon"] = 25, ["rare"] = 150, ["mythic"] = 500, ["special"] = 100, ["bonus"] = 300,
    };

    public StarterSpec Starter { get; init; } = new();

    public DailySpec Dailies { get; init; } = new();

    public PracticeSpec Practice { get; init; } = new();

    public AnteSpec Ante { get; init; } = new();

    /// <summary>The store's forum on the website: what the regulars write when they look for a game.</summary>
    public ForumSpec Forum { get; init; } = new();

    /// <summary>Single cards: the store's case, the forum's listings and the player's own sale posts.</summary>
    public MarketSpec Market { get; init; } = new();

    /// <summary>The online singles market, the computer's second website (see <see cref="MartSpec"/>).</summary>
    public MartSpec Mart { get; init; } = new();

    /// <summary>The drop shop (see <see cref="DropSpec"/>).</summary>
    public DropSpec Drops { get; init; } = new();

    /// <summary>Reputation tiers, lowest first: each one opens the regulars of its tier (and the ones below).</summary>
    public IReadOnlyList<TierSpec> Tiers { get; init; } = new[] { new TierSpec("Newcomer", 0) };

    /// <summary>The challenges a week's ones are drawn from.</summary>
    public IReadOnlyList<ChallengeSpec> Challenges { get; init; } = Array.Empty<ChallengeSpec>();

    public int ChallengesPerWeek { get; init; } = 3;

    public OfferSpec Offers { get; init; } = new();

    /// <summary>The store's calendar: events on fixed days of the week or of the month.</summary>
    public IReadOnlyList<EventSpec> Events { get; init; } = Array.Empty<EventSpec>();

    /// <summary>Names of visitors who fill an event's seats after the regulars.</summary>
    public IReadOnlyList<string> Visitors { get; init; } = Array.Empty<string>();

    /// <summary>Sets whose boosters the store sells (each needs a booster definition).</summary>
    public IReadOnlyList<string> Sets { get; init; } = Array.Empty<string>();

    /// <summary>The featured set rotates every week (Monday, UTC) through this list; it is the daily matches' booster prize.</summary>
    public IReadOnlyList<string> Featured { get; init; } = Array.Empty<string>();

    /// <summary>Preconstructed decks the store sells (module deck names).</summary>
    public IReadOnlyList<PreconSpec> Precons { get; init; } = Array.Empty<PreconSpec>();

    /// <summary>
    /// The decks a prize with <see cref="PrizeSpec.GiftDeck"/> gives one of (module deck names, "&lt;set code&gt;-…"): the stores'
    /// free decks, given away in real life rather than sold.
    /// </summary>
    public IReadOnlyList<string> GiftDecks { get; init; } = Array.Empty<string>();

    /// <summary>The store's regulars, the daily matches' opponents.</summary>
    public IReadOnlyList<OpponentSpec> Opponents { get; init; } = Array.Empty<OpponentSpec>();

    /// <summary>Who the player meets and how strong they are (see <see cref="MatchmakingSpec"/>).</summary>
    public MatchmakingSpec Matchmaking { get; init; } = new();

    /// <summary>The player's mailbox on the computer: the store owner's mails and the daily matches' challenges.</summary>
    public MailSpec Mail { get; init; } = new();

    /// <summary>The store owner's guided tour of the career, shown once a new career starts.</summary>
    public IReadOnlyList<GuideStep> Tour { get; init; } = GuideStep.DefaultTour;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static CareerContent Parse(string json)
    {
        var content = JsonSerializer.Deserialize<CareerContent>(json, Options) ?? throw new FormatException("Empty career settings.");
        if (content.Featured.Count == 0) throw new FormatException("Career settings need at least one \"featured\" set.");
        if (content.Opponents.Count == 0 || content.Opponents.Any(o => o.Decks.Count == 0))
            throw new FormatException("Career settings need \"opponents\", each with at least one deck.");
        if (content.Starter.Decks.Count == 0) throw new FormatException("Career settings need starter \"decks\" to choose from.");
        return content;
    }
}

/// <param name="Cash">Cash a new career starts with.</param>
/// <param name="Boosters">Boosters of the featured set a new career starts with.</param>
/// <param name="Decks">The preconstructed decks a new career may start with (module deck names).</param>
public sealed record StarterSpec(int Cash = 1000, int Boosters = 3, IReadOnlyList<string>? Decks = null)
{
    public IReadOnlyList<string> Decks { get; init; } = Decks ?? Array.Empty<string>();

    /// <summary>How each starter deck is shown to a new player choosing one (by deck name; a deck without one is shown plainly).</summary>
    public IReadOnlyDictionary<string, DeckPitch> Pitches { get; init; } = new Dictionary<string, DeckPitch>();
}

/// <summary>A starter deck as a new player sees it when choosing: its signature card and what it is about.</summary>
/// <param name="KeyCard">The card that stands for the deck's theme (a card of the deck: its printing there is shown).</param>
/// <param name="Text">How the deck wins, in plain words.</param>
/// <param name="Style">One or two words: "Aggressive", "Flyers"...</param>
/// <param name="Difficulty">1 (easy to play) to 3 (for players who know the game).</param>
/// <param name="Also">A few more of the deck's cards shown beside the key card.</param>
public sealed record DeckPitch(string KeyCard, string Text = "", string Style = "", int Difficulty = 1, IReadOnlyList<string>? Also = null)
{
    public IReadOnlyList<string> Also { get; init; } = Also ?? Array.Empty<string>();
}

/// <summary>
/// The mailbox. Texts may hold {owner}, {store}, {forum}, {mart}, {player}, {cash}, {boosters}, {featured}, {perDay},
/// {win}, {winBoosters}; a challenge's also {name} (the regular), {style} and {colors} (their deck's).
/// </summary>
/// <summary>The store owner's story of a shipment of an older set: a headline and the text ("{set}" is filled in).</summary>
public sealed record ShipmentSpec
{
    public string Title { get; init; } = "";
    public string Text { get; init; } = "";
}

public sealed record MailSpec
{
    /// <summary>The mail service's name, shown on the browser's tab and the mailbox page.</summary>
    public string Service { get; init; } = "Mail";

    /// <summary>The store owner's name: the welcome, the gift and the tour are theirs.</summary>
    public string Owner { get; init; } = "The owner";

    public string WelcomeSubject { get; init; } = "Welcome to {store}";

    /// <summary>The first mail, read before the career starts: its paragraphs, then a link to choose a deck.</summary>
    public IReadOnlyList<string> Welcome { get; init; } = new[] { "Come and play at {store}. Pick a deck to start with:" };

    public string WelcomeLink { get; init; } = "Choose your deck";

    public string GiftSubject { get; init; } = "Your welcome gift";

    /// <summary>The mail that comes with the starting cash and boosters.</summary>
    public IReadOnlyList<string> Gift { get; init; } = new[] { "You get {cash} and {boosters} boosters of {featured}. They are on the \"My log\" page." };

    /// <summary>A daily match's challenge: one subject and one body at random (fixed for that day's match).</summary>
    public IReadOnlyList<string> ChallengeSubjects { get; init; } = new[] { "{name} challenges you" };

    public IReadOnlyList<string> Challenges { get; init; } = new[] { "Up for a game today? I'm playing {colors}." };
}

/// <summary>
/// A step of a guided tour: what the owner says while showing a target. Targets: "mail", "web:&lt;page&gt;" (forum,
/// regulars, challenges, standings, cards), "tab:mart", "room", "room:&lt;spot&gt;" (computer, decks, collection,
/// door), "store", "store:&lt;spot&gt;" (boosters, precons, counter, offers, mats); "" says it with nothing shown.
/// </summary>
public sealed record GuideStep(string Target, string Text)
{
    public static readonly IReadOnlyList<GuideStep> DefaultTour = new GuideStep[]
    {
        new("mail", "This is your mailbox: the regulars send their challenges for the daily matches here."),
        new("web:forum", "The forum has the day's events and the players' posts."),
        new("web:regulars", "The regulars: who plays at the store."),
        new("web:challenges", "This week's challenges."),
        new("web:standings", "The standings."),
        new("web:cards", "Your log: unopened boosters and news."),
        new("room:decks", "Your decks."),
        new("room:collection", "Your cards."),
        new("room:door", "The way to the store."),
        new("store:boosters", "Boosters."),
        new("store:precons", "Preconstructed decks."),
        new("store:counter", "The counter buys your cards."),
        new("store:mats", "Playmats."),
        new("mail", "Your first challenge is in your mailbox. Good luck!"),
    };
}

/// <param name="PerDay">Daily matches each real day (UTC); unplayed ones are lost.</param>
/// <param name="Win">Cash for a win when the player chose cash.</param>
/// <param name="Loss">Cash for a loss, whatever was chosen.</param>
/// <param name="WinBoosters">Boosters of the featured set for a win when the player chose boosters.</param>
public sealed record DailySpec(int PerDay = 2, int Win = 450, int Loss = 100, int WinBoosters = 1);

/// <param name="PaidPerDay">Practice matches a day that pay (the others count for nothing but practice).</param>
/// <param name="Win">Cash for a paid win.</param>
/// <param name="Loss">Cash for a paid loss.</param>
public sealed record PracticeSpec(int PaidPerDay = 3, int Win = 50, int Loss = 20);

/// <summary>
/// The website's forum: the regulars' posts offering ante and practice games (a title and a post, one of each at random),
/// and what they say when the player answers a practice post.
/// </summary>
public sealed record ForumSpec
{
    public string Name { get; init; } = "TCG Forum";
    public IReadOnlyList<string> AnteTitles { get; init; } = new[] { "Anyone up for an ante game?" };
    public IReadOnlyList<string> AnteBodies { get; init; } = new[] { "Looking for a game for keeps today. I've got a few cards I'm willing to put up. Send me a message!" };
    public IReadOnlyList<string> PracticeTitles { get; init; } = new[] { "Practice partner wanted" };
    public IReadOnlyList<string> PracticeBodies { get; init; } = new[] { "Testing a deck and need someone to play against. Just for fun, nothing on the line." };
    public IReadOnlyList<string> PracticeGreetings { get; init; } = new[] { "Hey, thanks for answering! Meet you at the store?" };

    /// <summary>Steps of the circuit announced but not held yet: the spotlight's circuit line ends with them, "(coming soon)".</summary>
    public IReadOnlyList<string> CircuitComingSoon { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Single cards (prices are fractions of a card's price of the day, see <c>CareerMarket.Price</c>). The store sells a case of
/// singles a day at a steady markup; other players list cards on the forum at prices that swing either way and haggle;
/// the player can post cards for sale there too, sold (or answered with a lower offer) over the following days. A
/// "special" printing is a card's other art in a set (borderless, showcase, extended art…): found in play boosters or
/// only in collector boosters. Nothing here applies before <see cref="Since"/>, so older careers replay as they were.
/// </summary>
public sealed record MarketSpec
{
    /// <summary>The first day singles are traded (the special-art prices start then too); null: never.</summary>
    public DateOnly? Since { get; init; }

    /// <summary>Cards in the store's case each day.</summary>
    public int SinglesPerDay { get; init; } = 20;

    /// <summary>The store's markup on a single by rarity (0.4: 40% over its price).</summary>
    public IReadOnlyDictionary<string, double> Markup { get; init; } = new Dictionary<string, double>
    {
        ["common"] = 0.4, ["uncommon"] = 0.35, ["rare"] = 0.3, ["mythic"] = 0.2, ["special"] = 0.3, ["bonus"] = 0.3,
    };

    /// <summary>How often each rarity is picked for a single (relative weights).</summary>
    public IReadOnlyDictionary<string, int> RarityWeights { get; init; } = new Dictionary<string, int>
    {
        ["common"] = 45, ["uncommon"] = 30, ["rare"] = 18, ["mythic"] = 7,
    };

    /// <summary>Chances that a single is a foil, a special art from play boosters, a special art from collector boosters.</summary>
    public double FoilChance { get; init; } = 0.15;
    public double SpecialPlayChance { get; init; } = 0.02;
    public double SpecialCollectorChance { get; init; } = 0.04;

    /// <summary>The forum has special arts this many times more often than the store.</summary>
    public double ForumSpecialFactor { get; init; } = 1.5;

    /// <summary>A special art's price compared with the card's usual price (also what the store pays back).</summary>
    public double SpecialPrice { get; init; } = 2;

    /// <summary>The least a special art costs, compared with the card's usual price: at the store, on the forum.</summary>
    public double StoreSpecialMin { get; init; } = 3;
    public double ForumSpecialMin { get; init; } = 2.5;

    /// <summary>Forum listings a day (between both).</summary>
    public int ListingsMin { get; init; } = 10;
    public int ListingsMax { get; init; } = 15;

    /// <summary>How far a forum price strays from the card's price by rarity: [least, most] (either way for listings; the most is the player's cap).</summary>
    public IReadOnlyDictionary<string, double[]> Spread { get; init; } = new Dictionary<string, double[]>
    {
        ["common"] = new[] { 0.3, 0.5 }, ["uncommon"] = new[] { 0.2, 0.4 }, ["rare"] = new[] { 0.15, 0.3 }, ["mythic"] = new[] { 0.1, 0.2 },
        ["special"] = new[] { 0.15, 0.3 }, ["bonus"] = new[] { 0.15, 0.3 },
    };

    /// <summary>A seller's lowest price, hidden, as a fraction of what they ask: between both.</summary>
    public double FloorMin { get; init; } = 0.85;
    public double FloorMax { get; init; } = 0.95;

    /// <summary>Offers the player can make on one listing.</summary>
    public int OfferAttempts { get; init; } = 2;

    /// <summary>Days a player's post stays up; how many posts at once.</summary>
    public int PostDays { get; init; } = 7;
    public int PostsMax { get; init; } = 10;

    /// <summary>Chance a day that a post sells: asking the card's price or less, and asking the most allowed (in between, in proportion).</summary>
    public double SellChanceFair { get; init; } = 0.5;
    public double SellChanceCap { get; init; } = 0.1;

    /// <summary>Chance a day of a lower offer instead, and how low it is (fractions of the asking price).</summary>
    public double OfferChance { get; init; } = 0.25;
    public double OfferMin { get; init; } = 0.7;
    public double OfferMax { get; init; } = 0.9;

    /// <summary>The forum's sale posts and the sellers' answers (one at random each time).</summary>
    public IReadOnlyList<string> ListingTitles { get; init; } = new[] { "WTS: {card}" };
    public IReadOnlyList<string> ListingBodies { get; init; } = new[] { "Selling my {card}. Asking {price}. Make me an offer if you like." };
    public IReadOnlyList<string> Accepts { get; init; } = new[] { "Deal! It's yours." };
    public IReadOnlyList<string> Counters { get; init; } = new[] { "Hmm, too low. Meet me at {price}?" };
    public IReadOnlyList<string> Declines { get; init; } = new[] { "No way, that's way too low." };
    public IReadOnlyList<string> BuyerOffers { get; init; } = new[] { "Would you take {price} for it?" };
}

/// <param name="PerDay">Ante matches a day.</param>
/// <param name="MinRatio">A regular plays only for a stake worth at least this share of what they put up.</param>
/// <param name="Offers">How many cards a regular offers to choose from.</param>
/// <param name="Declines">What a regular says turning a stake down (one at random).</param>
public sealed record AnteSpec(int PerDay = 3, double MinRatio = 0.8, IReadOnlyList<string>? Declines = null, int Offers = 4)
{
    public IReadOnlyList<string> Declines { get; init; } = Declines ?? new[] { "Nah, that's not worth it." };

    /// <summary>How a regular opens the chat, showing what they'd put up.</summary>
    public IReadOnlyList<string> Greetings { get; init; } = new[] { "Hey! Wanna play for keeps? Here's what I've got:" };

    /// <summary>How a regular asks for the player's stake once a card is chosen.</summary>
    public IReadOnlyList<string> AskStake { get; init; } = new[] { "Good pick. What are you putting up?" };

    /// <summary>How a regular takes a stake.</summary>
    public IReadOnlyList<string> Accepts { get; init; } = new[] { "Deal!" };

    /// <summary>How a regular ends the chat before the game.</summary>
    public IReadOnlyList<string> Farewells { get; init; } = new[] { "See you at the LGS, mate!" };
}

/// <param name="BargainRate">A bargain's price as a fraction of the card's value.</param>
/// <param name="TradeSpread">How far apart in value a trade's two cards may be (0.1: within 10%).</param>
/// <param name="RivalUpgrades">Cards a rival changes in their decks each week.</param>
/// <param name="RivalWeeks">Weeks rivals keep improving.</param>
public sealed record OfferSpec(double BargainRate = 0.6, double TradeSpread = 0.1, int RivalUpgrades = 2, int RivalWeeks = 12);

/// <param name="Name">Shown name ("Regular").</param>
/// <param name="Reputation">Reputation it takes.</param>
public sealed record TierSpec(string Name, int Reputation);

/// <summary>A goal for the week: <see cref="Kind"/> says what counts (see <see cref="CareerRules"/>).</summary>
/// <param name="Id">Stable id (kept in saves).</param>
/// <param name="Text">What to do, as shown.</param>
/// <param name="Kind">winDaily, winMatch, winAnte, winCheap (a deck worth at most Value cents), winMono, openBoosters, playPractice,
/// playEvent (the event <see cref="ChallengeSpec.Event"/> played through).</param>
/// <param name="Count">How many times.</param>
/// <param name="Value">The kind's amount (winCheap: the deck's highest value in cents).</param>
/// <param name="Cash">Reward in cents.</param>
/// <param name="Boosters">Reward in boosters of the featured set.</param>
public sealed record ChallengeSpec(string Id, string Text, string Kind, int Count = 1, int Value = 0, int Cash = 0, int Boosters = 0)
{
    /// <summary>playEvent: the id of the event that counts.</summary>
    public string Event { get; init; } = "";
}

/// <summary>An event on the store's calendar.</summary>
/// <param name="Id">Stable id (kept in saves).</param>
/// <param name="Name">Shown name.</param>
/// <param name="When">"daily", a day of the week ("Wednesday"), a weekday of the month ("firstFriday", "thirdSaturday",
/// "lastSunday"…) or a date ("2026-10-24"), or several separated by commas ("firstFriday,thirdFriday"); UTC days. The day the event starts (see <see cref="EventSpec.Days"/>).</param>
/// <param name="Kind">draft, constructed (a career deck, casual rules) or commander (a career Commander deck; pods of
/// <see cref="Players"/> play <see cref="Rounds"/> games, prizes by games won).</param>
/// <param name="Set">Draft: the set code, or "featured" for the week's featured set.</param>
/// <param name="Players">Seats, filled with computer players (the fewest, with <see cref="EventSpec.PlayersMax"/>).</param>
/// <param name="Rounds">Swiss rounds; 0: as many as the attendance calls for (see <see cref="CareerRules.SwissRounds"/>).</param>
/// <param name="BestOf">Games per match.</param>
/// <param name="Entry">Entry fee in cents.</param>
/// <param name="EntryBoosters">Draft: may enter with this many boosters of the event's set instead (0: no).</param>
/// <param name="EntryTokens">May enter with this many qualification tokens instead (0: no).</param>
/// <param name="MinTier">The reputation tier it takes.</param>
/// <param name="Prizes">The first prize that fits the player's result is theirs.</param>
public sealed record EventSpec(string Id, string Name, string When, string Kind, string Set = "featured", int Players = 8, int Rounds = 3,
    int BestOf = 1, int Entry = 0, int EntryBoosters = 0, int EntryTokens = 0, int MinTier = 0, IReadOnlyList<PrizeSpec>? Prizes = null)
{
    public IReadOnlyList<PrizeSpec> Prizes { get; init; } = Prizes ?? Array.Empty<PrizeSpec>();

    /// <summary>
    /// Commander events: the module decks the computer players bring. Constructed events: the module decks the visitors
    /// bring (empty: the store's preconstructed decks); the regulars bring their own.
    /// </summary>
    public IReadOnlyList<string> Decks { get; init; } = Array.Empty<string>();

    /// <summary>Played online at set times too (null: only against the computer, any time of its day).</summary>
    public OnlineSpec? Online { get; init; }

    /// <summary>The computer players it draws, with matchmaking (null: the middle level, set decks).</summary>
    public FieldSpec? Field { get; init; }

    /// <summary>
    /// Constructed events: the id of the module format the decks must be legal in ("standard", "modern"…); empty: any cards (casual).
    /// Commander events always use the Commander format.
    /// </summary>
    public string Format { get; init; } = "";

    /// <summary>The months it is held in (1–12); empty: every month.</summary>
    public IReadOnlyList<int> Months { get; init; } = Array.Empty<int>();

    /// <summary>How many days it runs from the day it starts: a player enters on any of them and plays its rounds over them; the rounds not played by then are lost (the player is dropped).</summary>
    public int Days { get; init; } = 1;

    /// <summary>The attendance is drawn between <see cref="Players"/> and this (0: always <see cref="Players"/>).</summary>
    public int PlayersMax { get; init; }

    /// <summary>The top of the Swiss standings that plays a single-elimination playoff (8: a top 8); 0: none.</summary>
    public int TopCut { get; init; }

    /// <summary>A cut by record after this many Swiss rounds (day 1): only the players with at least <see cref="CutPoints"/> match points play on. 0: none.</summary>
    public int CutAfter { get; init; }
    public int CutPoints { get; init; }

    /// <summary>Only the players qualified for this run of it may enter (prizes with <see cref="PrizeSpec.Qualifies"/> its id qualify them).</summary>
    public bool Invitational { get; init; }

    /// <summary>
    /// A step of the circuit (a qualifier, a championship): the forum puts it in the spotlight from 7 days before its first
    /// day to its last day, under the pinned post and at the top of the pinned post (see <see cref="CareerRules.Spotlight"/>).
    /// </summary>
    public bool Circuit { get; init; }

    /// <summary>Played at the big tournaments' table, on one mat for both players with the event's name on its crest (no playmats of their own).</summary>
    public bool TournamentMat { get; init; }

    /// <summary>The Swiss rounds' time limit in minutes (0: untimed); the playoff is untimed. See <see cref="Limited.LimitedEvent.RoundMinutes"/>.</summary>
    public int RoundMinutes { get; init; }
}

/// <summary>
/// An event played online: it starts at set times (players check in before; seats left empty get computer players,
/// and matches against them pay as offline). Unless it's PvP only, it can also be played against the computer any time
/// of its day, for prizes scaled by <see cref="OfflineScale"/>.
/// </summary>
public sealed record OnlineSpec
{
    /// <summary>Start times of its day, UTC ("20:00").</summary>
    public IReadOnlyList<string> Starts { get; init; } = Array.Empty<string>();

    /// <summary>Minutes before each start that check-in opens.</summary>
    public int CheckIn { get; init; } = 30;

    /// <summary>Only online: no version against the computer.</summary>
    public bool PvpOnly { get; init; }

    /// <summary>The share of the prizes the version against the computer pays (0 to 1); unused with <see cref="Prizes"/>.</summary>
    public double OfflineScale { get; init; } = 0.5;

    /// <summary>
    /// The prizes played online against people, when they are their own: the event's prizes are then the version against
    /// the computer's, as they are (online pays more without the offline prizes changing).
    /// </summary>
    public IReadOnlyList<PrizeSpec> Prizes { get; init; } = Array.Empty<PrizeSpec>();
}

/// <summary>A prize for a place (1 = first; <see cref="Place"/> covers places up to it) or for a number of match wins.</summary>
public sealed record PrizeSpec(int Place = 0, int Wins = -1, int Cash = 0, int Boosters = 0, int Tokens = 0, int Reputation = 0)
{
    /// <summary>The id of an event this prize qualifies the player for: its next run after this one.</summary>
    public string Qualifies { get; init; } = "";

    /// <summary>Only when the event had at least this many players (the next prize that fits applies otherwise).</summary>
    public int MinPlayers { get; init; }

    /// <summary>Boosters of a given set and kind (collector boosters, say), besides <see cref="Boosters"/> of the event's set.</summary>
    public IReadOnlyList<SealedPrize> Sealed { get; init; } = Array.Empty<SealedPrize>();

    /// <summary>
    /// Also one of the content's <see cref="CareerContent.GiftDecks"/>, at random: one of the prize set's (the featured set's;
    /// a draft's set) when it has any, otherwise any of them. Its cards join the collection and it joins the player's decks.
    /// </summary>
    public bool GiftDeck { get; init; }
}

/// <summary>
/// Boosters a prize gives: <paramref name="Set"/> is a set code, "featured" (the week's featured set) or "event" (a draft's
/// set; the featured set for other events), <paramref name="Kind"/> the booster kind ("" for play or draft boosters,
/// "collector", "set").
/// </summary>
public sealed record SealedPrize(string Set = "featured", string Kind = "", int Count = 1);

/// <param name="Deck">Module deck name.</param>
/// <param name="Price">Price in cents; 0 uses the store's default.</param>
public sealed record PreconSpec(string Deck, int Price = 0)
{
    /// <summary>More decks sold together with <see cref="Deck"/> as one product (a starter kit of two decks built to play each other).</summary>
    public IReadOnlyList<string> With { get; init; } = Array.Empty<string>();

    /// <summary>The product's name when it is more than one deck.</summary>
    public string? Name { get; init; }

    /// <summary>Sealed boosters of <see cref="BoosterSet"/> packed with the deck (an intro pack holds its deck and a booster).</summary>
    public int Boosters { get; init; }

    /// <summary>The set code of <see cref="Boosters"/> (its play or draft booster).</summary>
    public string? BoosterSet { get; init; }

    /// <summary>
    /// How many of <see cref="AllDecks"/> each copy of the product holds, all different and picked at random (a pack with two of
    /// a set's five small decks); 0: all of them.
    /// </summary>
    public int Pick { get; init; }

    /// <summary>
    /// The ways a product's decks come together, when not every combination exists: each copy holds one of these at random. An
    /// entry is a deck, or several with '|' between them, one of which is picked at random ("white-a|white-b").
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Contents { get; init; } = Array.Empty<IReadOnlyList<string>>();

    /// <summary>How many decks a copy holds when they are picked at random; 0 when every copy is the same.</summary>
    public int RandomDecks => Contents.Count > 0 ? Contents[0].Count : Pick;

    /// <summary>The decks one copy of the product holds.</summary>
    public IReadOnlyList<string> Draw(Random random)
    {
        if (Contents.Count > 0)
            return Contents[random.Next(Contents.Count)].Select(entry => entry.Split('|') is var any && any.Length > 1 ? any[random.Next(any.Length)] : entry).ToList();
        var decks = AllDecks.ToList();
        while (Pick > 0 && decks.Count > Pick) decks.RemoveAt(random.Next(decks.Count));
        return decks;
    }

    /// <summary>Every deck the product contains (or may contain, see <see cref="Pick"/> and <see cref="Contents"/>), <see cref="Deck"/> first.</summary>
    public IEnumerable<string> AllDecks => With.Prepend(Deck).Concat(Contents.SelectMany(c => c).SelectMany(entry => entry.Split('|'))).Distinct();
}

/// <param name="Id">Stable id (kept in saves).</param>
/// <param name="Name">Shown name.</param>
/// <param name="Style">One line about how they play.</param>
/// <param name="Decks">Module deck names they play.</param>
/// <param name="Tier">The reputation tier the player needs to meet them (index in <see cref="CareerContent.Tiers"/>).</param>
/// <param name="Rival">A rival improves their decks every week of the career.</param>
public sealed record OpponentSpec(string Id, string Name, string Style = "", IReadOnlyList<string>? Decks = null, int Tier = 0, bool Rival = false)
{
    public IReadOnlyList<string> Decks { get; init; } = Decks ?? Array.Empty<string>();

    /// <summary>How well they play, 1 (a newcomer) to 5 (the strongest).</summary>
    public int Level { get; init; } = 3;

    /// <summary>Always at the store (with matchmaking, the others come and go; rivals are always there).</summary>
    public bool Core { get; init; }
}
