// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games.Cards;

namespace Arcanum.Games.Example;

public enum LanternKind
{
    /// <summary>An attack: its power dims the opponent's light, unless they guard.</summary>
    Strike,

    /// <summary>Does what it says and is discarded.</summary>
    Charm,

    /// <summary>Stays in play and strikes once each turn, from the turn after it was played.</summary>
    Keeper,
}

/// <summary>What a card does: a strike when it gets past the guard, another card when it is played.</summary>
/// <param name="Draw">Cards its player draws.</param>
/// <param name="Light">Light its player gains.</param>
/// <param name="Burn">Light the opponent loses; it can't be guarded.</param>
/// <param name="Snuff">Cards the opponent discards at random.</param>
public sealed record LanternEffect(int Draw = 0, int Light = 0, int Burn = 0, int Snuff = 0)
{
    public static readonly LanternEffect None = new();

    /// <summary>The effect as the card says it.</summary>
    public string Text
    {
        get
        {
            var parts = new List<string>();
            if (Draw > 0) parts.Add(Draw == 1 ? "draw a card" : $"draw {Draw} cards");
            if (Light > 0) parts.Add($"gain {Light} light");
            if (Burn > 0) parts.Add($"your opponent loses {Burn} light");
            if (Snuff > 0) parts.Add(Snuff == 1 ? "your opponent discards a card at random" : $"your opponent discards {Snuff} cards at random");
            var text = string.Join(", then ", parts);
            return text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..] + ".";
        }
    }
}

/// <summary>
/// A card of the game: the common part of any card (<see cref="CardInfo"/>) and this game's own facts. Card text is always
/// in English, like every game's; the screens' own words are translated.
/// </summary>
/// <param name="Cost">The fuel it takes to play it, paid by discarding other cards.</param>
/// <param name="Power">The light a strike takes away.</param>
/// <param name="Guard">The power it stops when it guards.</param>
/// <param name="Fuel">What it pays when it is discarded for another card.</param>
public sealed record LanternCard(string Key, LanternKind Kind, int Cost, int Power, int Guard, int Fuel) : CardInfo
{
    public override string RulesId => Key;

    public LanternEffect Effect { get; init; } = LanternEffect.None;

    public string Text => (Kind, Effect.Text) switch
    {
        (_, "") => "",
        (LanternKind.Strike, var text) => "When it hits: " + char.ToLowerInvariant(text[0]) + text[1..],
        (LanternKind.Keeper, var text) => "When played: " + char.ToLowerInvariant(text[0]) + text[1..],
        (_, var text) => text,
    };
}

/// <summary>
/// The game's cards, written in the code: an example needs no content module. A game with many cards reads them from its
/// module instead.
/// </summary>
public static class LanternCards
{
    private static LanternCard Strike(string name, int cost, int power, int guard, int fuel, LanternEffect? hit = null) => Make(name, LanternKind.Strike, cost, power, guard, fuel, hit);
    private static LanternCard Charm(string name, int cost, int guard, int fuel, LanternEffect effect) => Make(name, LanternKind.Charm, cost, 0, guard, fuel, effect);
    private static LanternCard Keeper(string name, int cost, int power, int guard, int fuel, LanternEffect? played = null) => Make(name, LanternKind.Keeper, cost, power, guard, fuel, played);

    private static LanternCard Make(string name, LanternKind kind, int cost, int power, int guard, int fuel, LanternEffect? effect) =>
        new(name.ToLowerInvariant().Replace(' ', '-'), kind, cost, power, guard, fuel) { Name = name, Effect = effect ?? LanternEffect.None };

    public static IReadOnlyList<LanternCard> All { get; } = new[]
    {
        Strike("Ashwhip Flick", cost: 0, power: 1, guard: 3, fuel: 3),
        Strike("Hasty Glimmer", cost: 0, power: 2, guard: 1, fuel: 2),
        Strike("Tossed Cinder", cost: 1, power: 3, guard: 2, fuel: 2),
        Strike("Wicklash", cost: 1, power: 3, guard: 2, fuel: 2, new(Draw: 1)),
        Strike("Flask of Lamp Oil", cost: 2, power: 5, guard: 3, fuel: 2),
        Strike("Paired Flares", cost: 2, power: 3, guard: 2, fuel: 1, new(Burn: 2)),
        Strike("Moth Cloud", cost: 2, power: 4, guard: 2, fuel: 2, new(Snuff: 1)),
        Strike("Dropped Chandelier", cost: 3, power: 7, guard: 3, fuel: 1),
        Strike("Midnight Bonfire", cost: 4, power: 9, guard: 2, fuel: 1),
        Charm("Trimmed Wick", cost: 1, guard: 2, fuel: 2, new(Draw: 2)),
        Charm("Topped-Up Oil", cost: 1, guard: 3, fuel: 2, new(Light: 3)),
        Charm("Draughty Window", cost: 1, guard: 2, fuel: 2, new(Burn: 1, Snuff: 1)),
        Charm("Wandering Ember", cost: 1, guard: 1, fuel: 3, new(Burn: 2)),
        Charm("Late Summer Dusk", cost: 2, guard: 2, fuel: 1, new(Light: 5)),
        Charm("Bucket of Drizzle", cost: 2, guard: 3, fuel: 1, new(Snuff: 2)),
        Charm("Bonfire Chorus", cost: 3, guard: 2, fuel: 1, new(Draw: 3)),
        Keeper("Candlewick Child", cost: 1, power: 2, guard: 2, fuel: 2),
        Keeper("Lamppost Hound", cost: 2, power: 3, guard: 2, fuel: 2),
        Keeper("Stained Glass Owl", cost: 2, power: 2, guard: 3, fuel: 1, new(Draw: 1)),
        Keeper("Warden of the Last Lamp", cost: 3, power: 4, guard: 3, fuel: 1),
    };

    public static LanternCard Get(string name) => All.FirstOrDefault(c => c.Name == name) ?? throw new ArgumentException($"No card is called '{name}'.", nameof(name));

    private static IReadOnlyList<LanternCard> Deck(params (string Name, int Count)[] cards) => cards.SelectMany(c => Enumerable.Repeat(Get(c.Name), c.Count)).ToList();

    /// <summary>Strikes fast and thinks later.</summary>
    public static IReadOnlyList<LanternCard> Blaze { get; } = Deck(("Ashwhip Flick", 3), ("Hasty Glimmer", 3), ("Tossed Cinder", 4), ("Wicklash", 3), ("Flask of Lamp Oil", 3),
        ("Paired Flares", 3), ("Dropped Chandelier", 2), ("Midnight Bonfire", 1), ("Wandering Ember", 3), ("Trimmed Wick", 2), ("Candlewick Child", 2), ("Lamppost Hound", 1));

    /// <summary>Guards, gathers keepers and outlasts.</summary>
    public static IReadOnlyList<LanternCard> Vigil { get; } = Deck(("Ashwhip Flick", 3), ("Tossed Cinder", 3), ("Moth Cloud", 3), ("Flask of Lamp Oil", 2), ("Topped-Up Oil", 3),
        ("Late Summer Dusk", 1), ("Draughty Window", 2), ("Bucket of Drizzle", 1), ("Bonfire Chorus", 1), ("Trimmed Wick", 2), ("Candlewick Child", 2), ("Lamppost Hound", 3),
        ("Stained Glass Owl", 2), ("Warden of the Last Lamp", 2));
}
