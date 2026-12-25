// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;

namespace Arcanum.Engine.Mana;

/// <summary>A hybrid symbol such as {G/W}: paid with either type of mana.</summary>
/// <summary>A hybrid symbol; <paramref name="Phyrexian"/> for a Phyrexian hybrid one ({G/U/P}), also payable with 2 life (rule 107.4f).</summary>
public readonly record struct HybridPip(ManaType First, ManaType Second, bool Phyrexian = false)
{
    public override string ToString() => Phyrexian ? $"{{{First.ToSymbol()}/{Second.ToSymbol()}/P}}" : $"{{{First.ToSymbol()}/{Second.ToSymbol()}}}";
}

/// <summary>
/// A mana cost such as {2}{G}{G}, {X}{R} or {1}{G/W}. Payment works on concrete costs: X is replaced by the chosen
/// number (<see cref="WithX"/>) and each hybrid symbol by one of its halves (<see cref="Variants"/>).
/// </summary>
public sealed record ManaCost
{
    public static readonly ManaCost Zero = new(0, Array.Empty<ManaType>());

    public int Generic { get; }

    /// <summary>Specific-type pips (colored or {C}), in printed order.</summary>
    public IReadOnlyList<ManaType> Pips { get; }

    /// <summary>Hybrid symbols, each paid with either of its two types.</summary>
    public IReadOnlyList<HybridPip> Hybrid { get; }

    /// <summary>Number of {X} symbols.</summary>
    public int XCount { get; }

    /// <summary>Phyrexian symbols ({B/P}): each paid with its type of mana or with 2 life (rule 107.4f).</summary>
    public IReadOnlyList<ManaType> Phyrexian { get; init; } = Array.Empty<ManaType>();

    /// <summary>Monocolored hybrid symbols ({2/W}): each paid with one mana of its color or two generic mana; mana value 2 each (rule 107.4e, 202.3f).</summary>
    public IReadOnlyList<ManaType> MonoHybrid { get; init; } = Array.Empty<ManaType>();

    /// <summary>
    /// Generic reductions not yet applied because the cost has too little generic mana until its monocolored hybrid symbols are paid
    /// as generic mana: applied to each variant (rule 601.2f, reductions apply to the total cost).
    /// </summary>
    public int PendingGenericReduction { get; init; }

    /// <summary>"You may spend colorless mana as though it were mana of any color to cast that spell": each colored symbol may also take {C}.</summary>
    public bool ColorlessPaysColored { get; init; }

    /// <summary>
    /// How many of the generic mana are {S} symbols (rule 107.4h): each paid with one mana from a snow source. Counted in
    /// <see cref="Generic"/> (each is mana value 1), so a cost that drops this only treats them as generic.
    /// </summary>
    public int Snow { get; init; }

    /// <summary>The cost with X chosen as 0 for good.</summary>
    public ManaCost WithoutX() => XCount == 0 ? this : new ManaCost(Generic, Pips, Hybrid) { Phyrexian = Phyrexian, MonoHybrid = MonoHybrid, PendingGenericReduction = PendingGenericReduction, ColorlessPaysColored = ColorlessPaysColored, Snow = Snow };

    /// <summary>The cost with its {S} symbols taken out (paid separately, from snow sources).</summary>
    public ManaCost WithoutSnow() => Snow == 0 ? this : new ManaCost(Generic - Snow, Pips, Hybrid, XCount) { Phyrexian = Phyrexian, MonoHybrid = MonoHybrid, PendingGenericReduction = PendingGenericReduction, ColorlessPaysColored = ColorlessPaysColored };

    public ManaCost(int generic, IReadOnlyList<ManaType> pips, IReadOnlyList<HybridPip>? hybrid = null, int xCount = 0)
    {
        if (generic < 0) throw new ArgumentOutOfRangeException(nameof(generic));
        Generic = generic;
        Pips = pips;
        Hybrid = hybrid ?? Array.Empty<HybridPip>();
        XCount = xCount;
    }

    /// <summary>Mana value (X counts as 0 outside the stack, rule 202.3e).</summary>
    public int ManaValue => Generic + Pips.Count + Hybrid.Count + Phyrexian.Count + 2 * MonoHybrid.Count;

    public bool IsConcrete => Hybrid.Count == 0 && XCount == 0 && Phyrexian.Count == 0 && MonoHybrid.Count == 0;

    /// <summary>This cost plus extra generic mana (cost increases such as commander tax).</summary>
    public ManaCost PlusGeneric(int extra) => extra == 0 ? this : new ManaCost(Generic + extra, Pips, Hybrid, XCount) { Phyrexian = Phyrexian, MonoHybrid = MonoHybrid, PendingGenericReduction = PendingGenericReduction, ColorlessPaysColored = ColorlessPaysColored, Snow = Snow };

    /// <summary>
    /// This cost raised so that paying it takes at least <paramref name="mana"/> mana (each Phyrexian symbol counts as one, also when paid with
    /// life): more generic mana. A {2/W} symbol paid with {W} is one mana: where that falls short, it's {2} (which {W} and the {1} added pay too).
    /// </summary>
    public ManaCost AtLeast(int mana)
    {
        var cost = this;
        while (mana - (cost.Generic + cost.Pips.Count + cost.Hybrid.Count + cost.Phyrexian.Count + cost.MonoHybrid.Count) is > 0 and var missing)
            cost = cost.MonoHybrid.Count == 0 ? cost.PlusGeneric(missing)
                : new ManaCost(cost.Generic + 2, cost.Pips, cost.Hybrid, cost.XCount)
                {
                    Phyrexian = cost.Phyrexian, MonoHybrid = cost.MonoHybrid.Skip(1).ToList(), PendingGenericReduction = cost.MonoHybrid.Count > 1 ? cost.PendingGenericReduction : 0,
                    ColorlessPaysColored = cost.ColorlessPaysColored, Snow = cost.Snow,
                };
        return cost;
    }

    /// <summary>This cost with up to <paramref name="amount"/> less generic mana (cost reductions; {S} symbols aren't generic, rule 118.7a).</summary>
    public ManaCost MinusGeneric(int amount) => amount <= 0 ? this : new ManaCost(Math.Max(Snow, Generic - amount), Pips, Hybrid, XCount)
    {
        Phyrexian = Phyrexian, MonoHybrid = MonoHybrid, Snow = Snow,
        ColorlessPaysColored = ColorlessPaysColored, PendingGenericReduction = PendingGenericReduction + (MonoHybrid.Count > 0 ? Math.Max(0, amount - (Generic - Snow)) : 0),
    };

    /// <summary>
    /// This cost with up to <paramref name="amount"/> fewer mana symbols of one color ("costs {U} less", rule 118.7c): that color's
    /// symbols, then hybrid and Phyrexian symbols with it. Never the generic part.
    /// </summary>
    public ManaCost MinusColored(ManaType color, int amount)
    {
        if (amount <= 0) return this;
        var pips = Pips.ToList();
        var hybrid = Hybrid.ToList();
        var phyrexian = Phyrexian.ToList();
        for (; amount > 0; amount--)
        {
            if (pips.Remove(color)) continue;
            int h = hybrid.FindIndex(p => p.First == color || p.Second == color);
            if (h >= 0) { hybrid.RemoveAt(h); continue; }
            if (!phyrexian.Remove(color)) break;
        }
        return new ManaCost(Generic, pips, hybrid, XCount) { Phyrexian = phyrexian, MonoHybrid = MonoHybrid, PendingGenericReduction = PendingGenericReduction, ColorlessPaysColored = ColorlessPaysColored, Snow = Snow };
    }

    /// <summary>
    /// A colored reduction that "can reduce generic costs": what the colored requirement of that color can't take comes off the generic part.
    /// </summary>
    public ManaCost MinusColoredOrGeneric(ManaType color, int amount)
    {
        if (amount <= 0) return this;
        var reduced = MinusColored(color, amount);
        int taken = ColoredRequirementOf(color) - reduced.ColoredRequirementOf(color);
        return reduced.MinusGeneric(amount - taken);
    }

    private int ColoredRequirementOf(ManaType color) =>
        Pips.Count(p => p == color) + Hybrid.Count(p => p.First == color || p.Second == color) + Phyrexian.Count(p => p == color);

    /// <summary>
    /// This cost reduced by another mana cost, symbol by symbol (offering, rule 702.48a: "reduced by the sacrificed permanent's mana cost"): each
    /// symbol of <paramref name="by"/> takes off the same symbol here, else that much generic mana; its generic part takes off generic mana.
    /// </summary>
    public ManaCost MinusManaCost(ManaCost by)
    {
        var pips = Pips.ToList();
        var hybrid = Hybrid.ToList();
        var phyrexian = Phyrexian.ToList();
        var monoHybrid = MonoHybrid.ToList();
        int generic = by.Generic;
        foreach (var pip in by.Pips) if (!pips.Remove(pip)) generic++;
        foreach (var pip in by.Hybrid) if (!hybrid.Remove(pip)) generic++;
        foreach (var pip in by.Phyrexian) if (!phyrexian.Remove(pip)) generic++;
        foreach (var pip in by.MonoHybrid) if (!monoHybrid.Remove(pip)) generic += 2;
        return new ManaCost(Generic, pips, hybrid, XCount) { Phyrexian = phyrexian, MonoHybrid = monoHybrid, PendingGenericReduction = PendingGenericReduction, ColorlessPaysColored = ColorlessPaysColored, Snow = Snow }
            .MinusGeneric(generic);
    }

    /// <summary>The sum of two costs (a spell's cost plus kicker, for example).</summary>
    public ManaCost Plus(ManaCost other) =>
        new(Generic + other.Generic, Pips.Concat(other.Pips).ToList(), Hybrid.Concat(other.Hybrid).ToList(), XCount + other.XCount)
        {
            Phyrexian = Phyrexian.Concat(other.Phyrexian).ToList(), MonoHybrid = MonoHybrid.Concat(other.MonoHybrid).ToList(),
            ColorlessPaysColored = ColorlessPaysColored || other.ColorlessPaysColored, PendingGenericReduction = PendingGenericReduction + other.PendingGenericReduction, Snow = Snow + other.Snow,
        };

    /// <summary>The cost with each {X} replaced by <paramref name="x"/> generic mana.</summary>
    public ManaCost WithX(int x) => XCount == 0 ? this : new ManaCost(Generic + x * XCount, Pips, Hybrid) { Phyrexian = Phyrexian, MonoHybrid = MonoHybrid, PendingGenericReduction = PendingGenericReduction, ColorlessPaysColored = ColorlessPaysColored, Snow = Snow };

    /// <summary>
    /// The ways to pay its Phyrexian symbols (rule 107.4f): each set of them paid with life instead of mana, as the mana cost left (its other
    /// Phyrexian symbols now ordinary pips) and the life to pay (2 for each).
    /// </summary>
    public IEnumerable<(ManaCost Mana, int Life)> LifeOptions()
    {
        if (!HasLifeSymbols)
        {
            yield return (this, 0);
            yield break;
        }
        var lifeHybrid = Hybrid.Where(h => h.Phyrexian).ToList();
        var plainHybrid = Hybrid.Where(h => !h.Phyrexian).ToList();
        int symbols = Phyrexian.Count + lifeHybrid.Count;
        for (int mask = 0; mask < 1 << symbols; mask++)
        {
            var pips = Pips.ToList();
            var hybrid = plainHybrid.ToList();
            int life = 0;
            for (int i = 0; i < symbols; i++)
                if ((mask & (1 << i)) != 0) life += 2;
                else if (i < Phyrexian.Count) pips.Add(Phyrexian[i]);
                else hybrid.Add(lifeHybrid[i - Phyrexian.Count] with { Phyrexian = false }); // paid with mana: an ordinary hybrid symbol
            yield return (new ManaCost(Generic, pips, hybrid, XCount) { MonoHybrid = MonoHybrid, PendingGenericReduction = PendingGenericReduction, Snow = Snow, ColorlessPaysColored = ColorlessPaysColored }, life);
        }
    }

    /// <summary>Whether some symbol can be paid with life: a Phyrexian or Phyrexian hybrid symbol (rule 107.4f).</summary>
    public bool HasLifeSymbols => Phyrexian.Count > 0 || Hybrid.Any(h => h.Phyrexian);

    /// <summary>How many symbols can be paid with life (Phyrexian and Phyrexian hybrid symbols).</summary>
    public int LifeSymbolCount => Phyrexian.Count + Hybrid.Count(h => h.Phyrexian);

    /// <summary>The cost with its colored pips of <paramref name="type"/> made Phyrexian ("you may pay 2 life rather than pay that mana").</summary>
    public ManaCost PhyrexianFor(ManaType type) =>
        Pips.Contains(type) ? new ManaCost(Generic, Pips.Where(p => p != type).ToList(), Hybrid, XCount)
        { Phyrexian = Phyrexian.Concat(Pips.Where(p => p == type)).ToList(), MonoHybrid = MonoHybrid, PendingGenericReduction = PendingGenericReduction, Snow = Snow, ColorlessPaysColored = ColorlessPaysColored } : this;

    /// <summary>Every concrete cost this one can be paid as, choosing a half of each hybrid symbol.</summary>
    public IEnumerable<ManaCost> Variants() => ColorlessPaysColored ? ConcreteVariants().SelectMany(WithColorlessForColored).Distinct() : ConcreteVariants();

    /// <summary>A concrete cost with any number of its colored symbols paid with {C} instead (each choice once).</summary>
    private static IEnumerable<ManaCost> WithColorlessForColored(ManaCost v)
    {
        var colored = v.Pips.Where(p => p != ManaType.Colorless).GroupBy(p => p).Select(g => (Type: g.Key, Count: g.Count())).ToList();
        IEnumerable<List<ManaType>> Expand(int index)
        {
            if (index == colored.Count) { yield return v.Pips.Where(p => p == ManaType.Colorless).ToList(); yield break; }
            foreach (var rest in Expand(index + 1))
                for (int asColorless = 0; asColorless <= colored[index].Count; asColorless++)
                    yield return rest.Concat(Enumerable.Repeat(colored[index].Type, colored[index].Count - asColorless))
                        .Concat(Enumerable.Repeat(ManaType.Colorless, asColorless)).ToList();
        }
        foreach (var pips in Expand(0)) yield return new ManaCost(v.Generic, pips, null, v.XCount) { Snow = v.Snow };
    }

    private IEnumerable<ManaCost> ConcreteVariants()
    {
        if (Hybrid.Count == 0 && MonoHybrid.Count == 0)
        {
            yield return Phyrexian.Count == 0 ? this : new ManaCost(Generic, Pips.Concat(Phyrexian).ToList(), null, XCount) { Snow = Snow };
            yield break;
        }
        for (int mask = 0; mask < 1 << Hybrid.Count; mask++)
            for (int mono = 0; mono < 1 << MonoHybrid.Count; mono++)
            {
                var pips = Pips.Concat(Phyrexian).ToList();
                for (int i = 0; i < Hybrid.Count; i++) pips.Add((mask & (1 << i)) == 0 ? Hybrid[i].First : Hybrid[i].Second);
                int generic = Generic;
                // A {2/W} paid with its color, or with two generic mana.
                for (int i = 0; i < MonoHybrid.Count; i++)
                    if ((mono & (1 << i)) == 0) pips.Add(MonoHybrid[i]);
                    else generic += 2;
                yield return new ManaCost(Math.Max(Snow, generic - PendingGenericReduction), pips, null, XCount) { Snow = Snow };
            }
    }

    /// <summary>Colors of the colored symbols (W, U, B, R, G), in WUBRG order.</summary>
    public IReadOnlyList<string> Colors()
    {
        var types = Pips.Concat(Phyrexian).Concat(MonoHybrid).Concat(Hybrid.SelectMany(h => new[] { h.First, h.Second })).Where(t => t != ManaType.Colorless).ToHashSet();
        return new[] { ManaType.White, ManaType.Blue, ManaType.Black, ManaType.Red, ManaType.Green }
            .Where(types.Contains).Select(t => t.ToSymbol().ToString()).ToList();
    }

    public static ManaCost Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Zero;
        int generic = 0, x = 0, snow = 0;
        var pips = new List<ManaType>();
        var hybrid = new List<HybridPip>();
        var phyrexian = new List<ManaType>();
        var mono = new List<ManaType>();
        int i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i])) { i++; continue; }
            if (text[i] != '{') throw new FormatException($"Invalid mana cost '{text}'.");
            int close = text.IndexOf('}', i);
            if (close < 0) throw new FormatException($"Unclosed symbol in mana cost '{text}'.");
            string symbol = text.Substring(i + 1, close - i - 1);
            if (int.TryParse(symbol, out int n)) generic += n;
            else if (symbol is "X" or "x") x++;
            else if (symbol is "S" or "s") { generic++; snow++; }
            else if (symbol.Length == 1 && ManaTypeExtensions.TryParse(symbol[0], out var type)) pips.Add(type);
            else if (symbol.Length == 3 && symbol[1] == '/' && symbol[2] is 'P' or 'p' && ManaTypeExtensions.TryParse(symbol[0], out var ph)) phyrexian.Add(ph);
            else if (symbol.Length == 5 && symbol[1] == '/' && symbol[3] == '/' && symbol[4] is 'P' or 'p'
                     && ManaTypeExtensions.TryParse(symbol[0], out var pha) && ManaTypeExtensions.TryParse(symbol[2], out var phb))
                hybrid.Add(new HybridPip(pha, phb, Phyrexian: true));
            else if (symbol.Length == 3 && symbol[0] == '2' && symbol[1] == '/' && ManaTypeExtensions.TryParse(symbol[2], out var mh)) mono.Add(mh);
            else if (symbol.Length == 3 && symbol[1] == '/' && ManaTypeExtensions.TryParse(symbol[0], out var a) && ManaTypeExtensions.TryParse(symbol[2], out var b)
                     && symbol[2] != 'P' && symbol[2] != 'p')
                hybrid.Add(new HybridPip(a, b));
            else throw new FormatException($"Unsupported mana symbol '{{{symbol}}}' in '{text}'.");
            i = close + 1;
        }
        return new ManaCost(generic, pips, hybrid, x) { Phyrexian = phyrexian, MonoHybrid = mono, Snow = snow };
    }

    public override string ToString()
    {
        if (ManaValue == 0 && XCount == 0) return "{0}";
        var sb = new StringBuilder();
        for (int i = 0; i < XCount; i++) sb.Append("{X}");
        if (Generic > Snow) sb.Append('{').Append(Generic - Snow).Append('}');
        for (int i = 0; i < Snow; i++) sb.Append("{S}");
        foreach (var h in Hybrid) sb.Append(h);
        foreach (var m in MonoHybrid) sb.Append("{2/").Append(m.ToSymbol()).Append('}');
        foreach (var p in Phyrexian) sb.Append('{').Append(p.ToSymbol()).Append("/P}");
        foreach (var pip in Pips) sb.Append('{').Append(pip.ToSymbol()).Append('}');
        return sb.ToString();
    }

    public bool Equals(ManaCost? other) =>
        other is not null && Generic == other.Generic && XCount == other.XCount && Pips.SequenceEqual(other.Pips) && Hybrid.SequenceEqual(other.Hybrid)
        && Phyrexian.SequenceEqual(other.Phyrexian) && MonoHybrid.SequenceEqual(other.MonoHybrid) && PendingGenericReduction == other.PendingGenericReduction && Snow == other.Snow;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Generic);
        hash.Add(XCount);
        foreach (var pip in Pips) hash.Add(pip);
        foreach (var h in Hybrid) hash.Add(h);
        return hash.ToHashCode();
    }
}
