// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots.Limited;
using Arcanum.Data.CardData;
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Limited;
using Arcanum.Data.Localization;
using Arcanum.Data.Play;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Mana;
using Arcanum.Games.Cards;

namespace Arcanum.Games.Classic;

/// <summary>Draft and sealed in the classic game: decks of 40 cards or more, with any number of basic lands.</summary>
public sealed class ClassicLimited(CardDatabase cards, IReadOnlyList<FormatRules> formats) : ILimitedGame
{
    /// <summary>The limited format of the module, or a built-in one.</summary>
    public FormatRules Format { get; } = formats.FirstOrDefault(f => f.Limited) ?? new FormatRules { Id = "limited", Name = "Limited", MinDeckSize = 40, MaxCopies = 99, Limited = true };

    /// <summary>The basic land that makes each color.</summary>
    public static IReadOnlyDictionary<ManaType, string> Basics { get; } = new Dictionary<ManaType, string>
    {
        [ManaType.White] = "Plains", [ManaType.Blue] = "Island", [ManaType.Black] = "Swamp", [ManaType.Red] = "Mountain", [ManaType.Green] = "Forest",
    };

    private static readonly Dictionary<ManaType, string> LandColors = new()
    {
        [ManaType.White] = "f8f3d8", [ManaType.Blue] = "4ea4e6", [ManaType.Black] = "8a8090", [ManaType.Red] = "e8573e", [ManaType.Green] = "2fa45a",
    };

    public string FreeCardsTitle => Loc.T("Basic lands");
    public string BuilderHint => Loc.T("Click a card of your pool to put it in your deck; click a card in the deck list to take it out. Basic lands are free.");
    public string AutoBuildHint => Loc.T("Pick the best two colors and build a 40-card deck automatically");

    public CardGrouping Piles => ClassicCardGuide.Instance.ByColor;

    public IReadOnlyList<FreeCard> FreeCards(string? set) =>
        Basics.Select(b => new FreeCard(BasicLand(b.Key, set), LandColors[b.Key])).ToList();

    /// <summary>A basic land, in the set's printing when the set has one.</summary>
    private DeckEntry BasicLand(ManaType color, string? set)
    {
        var name = Basics[color];
        return set is not null && cards.Find(name)?.Record.Printings.Where(p => p.Set.Equals(set, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.CollectorNumber, Comparer<string>.Create(CollectorNumbers.Compare)).FirstOrDefault() is { } printing
            ? new DeckEntry(1, name, printing.Set.ToUpperInvariant(), printing.CollectorNumber)
            : new DeckEntry(1, name);
    }

    /// <summary>A card as the computer players judge it, with what the set's statistics say of it.</summary>
    private DraftOption Option(PoolCard card, DraftRatings? ratings)
    {
        var definition = DeckList.TryResolve(cards, card.ToEntry(), out var d) ? d : cards.Find(card.Name)!.Definition;
        return ratings?.Score(card.Name) is var (score, confidence)
            ? new DraftOption(definition, card.Rarity, score, confidence)
            : new DraftOption(definition, card.Rarity);
    }

    private List<DraftOption> Options(IEnumerable<PoolCard> pool, DraftRatings? ratings) => pool.Select(c => Option(c, ratings)).ToList();

    public int Pick(IReadOnlyList<PoolCard> pack, IReadOnlyList<PoolCard> picks, Random random, double skill, DraftRatings? ratings) =>
        DraftPicker.Pick(Options(pack, ratings), Options(picks, ratings), random, skill);

    /// <summary>A 40-card deck by a builder of this skill (see the draft bots), with basic lands of the set.</summary>
    public DeckList Build(IReadOnlyList<PoolCard> pool, string? set, double skill, DraftRatings? ratings)
    {
        var choice = LimitedDeckBuilder.Build(Options(pool, ratings), skill);
        var deck = LimitedDecks.FromPool(pool, choice.PoolCards.ToList());
        foreach (var (color, count) in choice.BasicLands.Where(kv => kv.Value > 0))
        {
            var basic = BasicLand(color, set);
            DeckList.Adjust(deck.Main, basic.Name, count, basic.Set, basic.Number);
        }
        return deck;
    }

    public IReadOnlyList<DeckIssue> Check(DeckList deck, IReadOnlyList<PoolCard> pool) => DeckValidator.ValidateLimited(deck, Format, pool, cards);

    public double Strength(DeckList deck) => Math.Max(1, deck.Main.Select(e => (e.Count, Card: cards.Find(e.Name)?.Definition))
        .Where(x => x.Card is { } c && !c.Is(CardType.Land)).Sum(x => CardRating.Rate(x.Card!) * x.Count));

    /// <summary>The deck's colors ("WU").</summary>
    public string InShort(DeckList deck) => string.Concat(deck.Main.Select(e => cards.Find(e.Name)?.Definition).OfType<CardDefinition>().Where(d => !d.Is(CardType.Land))
        .SelectMany(d => d.ColorList).Distinct().OrderBy(c => "WUBRG".IndexOf(c, StringComparison.Ordinal)));
}
