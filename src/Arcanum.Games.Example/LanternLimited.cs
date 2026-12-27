// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Limited;
using Arcanum.Data.Localization;
using Arcanum.Data.Play;
using Arcanum.Games.Cards;

namespace Arcanum.Games.Example;

/// <summary>
/// Draft and sealed: decks of 25 cards from boosters dealt from a cube of every card. A game whose cards come in sets gives
/// their boosters in its content module instead.
/// </summary>
public sealed class LanternLimited(ICardCatalog cards) : ILimitedGame
{
    private const int DeckSize = 25;

    public FormatRules Format { get; } = new() { Id = "limited", Name = "Limited", MinDeckSize = DeckSize, MaxCopies = 99, SideboardMax = 99, MaxPlayers = 2, Limited = true };

    // Enough copies for eight players to open six boosters each.
    public IReadOnlyList<GameCube> Cubes => new GameCube[] { new("shelf", Loc.T("The whole shelf"), string.Join('\n', LanternCards.All.Select(c => $"24 {c.Name}")), BoosterSize: 10) };

    public string BuilderHint => Loc.T("Click a card of your pool to put it in your deck; click a card in the deck list to take it out.");
    public string AutoBuildHint => Loc.T("Build a deck with the best 25 cards of your pool");
    public CardGrouping Piles => LanternGuide.Instance.Groupings[0];

    /// <summary>What a card is worth to a deck: what it does for its cost, and what it is worth in the hand.</summary>
    private double Worth(string name) => cards.Find(name) is not LanternListing { Card: var c } ? 0
        : c.Power * (c.Kind == LanternKind.Keeper ? 1.6 : 1) + c.Effect.Draw * 1.8 + c.Effect.Burn * 1.4 + c.Effect.Snuff * 1.5 + c.Effect.Light * 0.8 - c.Cost * 1.7 + (c.Guard + c.Fuel) * 0.8;

    public int Pick(IReadOnlyList<PoolCard> pack, IReadOnlyList<PoolCard> picks, Random random, double skill, DraftRatings? ratings) =>
        Enumerable.Range(0, pack.Count).MaxBy(i => Worth(pack[i].Name)
            - picks.Count(p => p.Name == pack[i].Name) * 0.2 // not the same card over and over
            + random.NextDouble() * (0.5 + (1 - skill) * 3));

    public DeckList Build(IReadOnlyList<PoolCard> pool, string? set, double skill, DraftRatings? ratings) =>
        LimitedDecks.FromPool(pool, Enumerable.Range(0, pool.Count).OrderByDescending(i => Worth(pool[i].Name)).Take(DeckSize).ToList());

    public IReadOnlyList<DeckIssue> Check(DeckList deck, IReadOnlyList<PoolCard> pool) => LimitedDecks.Check(deck, Format, pool, cards);

    public double Strength(DeckList deck) => Math.Max(1, deck.Main.Sum(e => Worth(e.Name) * e.Count));
}
