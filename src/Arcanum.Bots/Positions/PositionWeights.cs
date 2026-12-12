// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;

namespace Arcanum.Bots.Positions;

/// <summary>
/// The weights of <see cref="PositionEvaluator"/>. The defaults are fitted to who won from positions of games between bots
/// (tools/fit_position_weights.py on the positions EvaluatorTrainingData writes), each weight kept to its sign; those
/// too rare in the positions (and the commander ones, which the 1v1 games don't have) keep set values. They are read from
/// the embedded <c>position-weights.json</c>; ARCANUM_BOT_WEIGHTS (a path to such a file) replaces them, which is how
/// tournaments between bots try other weights.
/// </summary>
public sealed record PositionWeights
{
    /// <summary>Life, on a curve: the first points of life are worth more than the last (<c>Life × √(life / 20)</c>).</summary>
    public double Life { get; init; } = 10.06;
    /// <summary>A card in hand, up to seven.</summary>
    public double Card { get; init; } = 0.16;
    /// <summary>A land card in hand, on top of <see cref="Card"/> (a land in hand is usually worth less than a spell).</summary>
    public double HandLand { get; init; } = 0.28;
    /// <summary>A card in hand past seven.</summary>
    public double ExtraCard { get; init; } = 0.3;
    /// <summary>A land or other mana source, up to <see cref="ManaWanted"/>.</summary>
    public double Mana { get; init; } = 0.67;
    /// <summary>A mana source past <see cref="ManaWanted"/>.</summary>
    public double ExtraMana { get; init; } = -0.11;
    /// <summary>How many mana sources a deck wants before more count less.</summary>
    public double ManaWanted { get; init; } = 6;

    /// <summary>Any creature, before its stats.</summary>
    public double CreatureBase { get; init; } = 0;
    public double Power { get; init; } = 0.24;
    public double Toughness { get; init; } = 0.25;
    /// <summary>Evasion (flying, can't be blocked, shadow, fear...), per point of power.</summary>
    public double EvasivePower { get; init; } = 0.29;
    public double Deathtouch { get; init; } = 0.74;
    public double FirstStrike { get; init; } = 0;
    public double DoubleStrike { get; init; } = 2.18;
    public double Lifelink { get; init; } = 0;
    public double Trample { get; init; } = 1.41;
    public double Vigilance { get; init; } = 0.29;
    /// <summary>Hexproof, shroud, indestructible, protection: hard to remove.</summary>
    public double Protected { get; init; } = 0;
    /// <summary>Each text ability (triggered, activated, static) of a permanent.</summary>
    public double Ability { get; init; } = 0.03;
    /// <summary>Each ability that keeps giving value (triggered, or activated other than for mana), on top of <see cref="Ability"/>.</summary>
    public double Engine { get; init; } = 0;
    /// <summary>A creature that can't attack (defender, "can't attack").</summary>
    public double CantAttack { get; init; } = -1.23;

    /// <summary>A noncreature, nonland permanent, before its abilities.</summary>
    public double OtherPermanent { get; init; } = 0.12;
    /// <summary>A planeswalker, plus <see cref="Loyalty"/> per loyalty counter.</summary>
    public double Planeswalker { get; init; } = 0.75;
    public double Loyalty { get; init; } = 0.18;
    /// <summary>A token is worth this much less than a card with the same stats (it leaves nothing behind).</summary>
    public double Token { get; init; } = 0.08;

    /// <summary>Synergy on the battlefield: a payoff with what feeds it, per enabler (up to five per theme).</summary>
    public double Synergy { get; init; } = 0.13;
    /// <summary>The player's commander on the battlefield: the deck is built around it.</summary>
    public double CommanderOnBattlefield { get; init; } = 1.5;
    /// <summary>Each time a commander has been cast (its tax grows).</summary>
    public double CommanderTax { get; init; } = -0.3;

    /// <summary>The race: the share of an opponent's life we take each turn, minus the share they take of ours.</summary>
    public double Pressure { get; init; } = 0.55;
    /// <summary>An opponent can kill us on their next attack (halved when another player acts first).</summary>
    public double LethalDanger { get; init; } = -3.45;
    /// <summary>Each poison counter.</summary>
    public double Poison { get; init; } = -0.8;
    /// <summary>Each point of the most damage one commander has dealt us.</summary>
    public double CommanderDamage { get; init; } = -0.25;
    /// <summary>Each card fewer than five in the library.</summary>
    public double ShortLibrary { get; init; } = -1;

    /// <summary>How many "cards" of difference make a clear lead: the score is a sigmoid of the difference over this.</summary>
    public double Scale { get; init; } = 4;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static PositionWeights Parse(string json) => JsonSerializer.Deserialize<PositionWeights>(json, Json) ?? new PositionWeights();

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>The weights in use: ARCANUM_BOT_WEIGHTS if set, else the embedded defaults.</summary>
    public static PositionWeights Default { get; set; } = LoadDefault();

    private static PositionWeights LoadDefault()
    {
        if (Environment.GetEnvironmentVariable("ARCANUM_BOT_WEIGHTS") is { Length: > 0 } path) return Parse(File.ReadAllText(path));
        using var stream = typeof(PositionWeights).Assembly.GetManifestResourceStream("Arcanum.Bots.Positions.position-weights.json");
        if (stream is null) return new PositionWeights();
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }
}
