// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Localization;
using Arcanum.Data.Play;
using Arcanum.Games.Cards;

namespace Arcanum.Games.Example;

/// <summary>
/// The game's content: its cards from the code, one format and two ready decks. Decks are checked by the platform's own
/// rules (size and copies), which is all this game asks of them.
/// </summary>
public sealed class LanternContent() : GameContent(LanternGuide.Instance, new CardCatalog(LanternListing.All, LanternSearch.Instance), new[] { Duel })
{
    public static FormatRules Duel { get; } = new()
    {
        Id = "duel", Name = "Duel", Description = "30 cards or more, up to 4 of each. The one whose light goes out loses.", MinDeckSize = 30, SideboardMax = 0, MaxPlayers = 2,
    };

    public override IReadOnlyList<ReadyDeck> ReadyDecks { get; } = new ReadyDeck[]
    {
        new("blaze", "Blaze", Duel.Id, List(LanternCards.Blaze)), new("vigil", "Vigil", Duel.Id, List(LanternCards.Vigil)),
    };

    private static string List(IReadOnlyList<LanternCard> deck) => string.Join('\n', deck.GroupBy(c => c.Name).Select(g => $"{g.Count()} {g.Key}"));

    public override IReadOnlyList<FormatFact> Facts(FormatRules format) =>
        base.Facts(format).Prepend(new(Loc.T("Light"), $"{LanternMatch.StartingLight}", Loc.T($"{LanternMatch.StartingLight} light"))).ToList();

    public override ILimitedGame Limited => _limited ??= new LanternLimited(Cards);
    private LanternLimited? _limited;

    public override OpeningHand Opening(DeckList deck, FormatRules format) => new(LanternMatch.HandSize);

    public override MatchSetup Setup(MatchOrder order) =>
        new LanternSetup(order.Seed, order.Seats, order.Decks.Select(d => (IReadOnlyList<LanternCard>)CardsOf<LanternListing>(d.Main).Select(l => l.Card).ToList()).ToList())
        {
            ComputerPace = order.ComputerPace,
        };
}
