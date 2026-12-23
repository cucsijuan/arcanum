// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>The classic game's cards on the board's pieces: how a <see cref="CardView"/> looks, and back from a node to its card.</summary>
public static class ClassicFaces
{
    /// <summary>Shows a card of the classic game.</summary>
    public static void Setup(this CardNode node, CardView view, bool showCostPips) => node.Setup(Of(view), showCostPips);

    /// <summary>Shows a pile of the classic game with this card on top.</summary>
    public static void Refresh(this ZonePile pile, int count, CardView? topCard, string note = "") =>
        pile.Refresh(count, topCard is null ? null : Of(topCard), note);

    /// <summary>The card a node shows.</summary>
    public static CardView? View(this CardNode node) => node.Face?.Card as CardView;

    public static CardId CardId(this CardNode node) => new(node.Id);

    public static CardNode? FindCard(this CardsViewer viewer, CardId id) => viewer.FindCard(id.Value);

    public static CardNode? FindCard(this HandView viewer, CardId id) => viewer.FindCard(id.Value);

    public static CardFace Of(CardView view) => Of(view, withOtherFace: true);

    /// <summary>A card as the deck screens list it, in a printing (null: the usual one).</summary>
    public static CardFace Listed(CardListing card, string? set, string? number, bool foil)
    {
        var entry = (Arcanum.Data.CardData.CardEntry)card;
        return Of(Menu.MenuKit.CardViewOf(App.Instance.Cards is { } cards && cards.TryGet(entry.Name, set, number, foil, out var printed) ? printed : entry.Definition));
    }

    private static CardFace Of(CardView view, bool withOtherFace)
    {
        // A face-down spell or permanent shows the card back, with its face-down P/T on the battlefield (rule 708.2).
        bool faceUp = !view.IsHidden && !view.FaceDown, inPlay = !view.IsHidden && view.Zone == Zone.Battlefield;
        return new CardFace
        {
            Id = view.Id.Value,
            Name = view.Name,
            FaceUp = faceUp,
            ImageKey = faceUp ? CardImageCache.KeyFor(view) : null,
            UpsideDown = view.Flipped, // a flipped flip card is read from its other end
            Foil = view is { Foil: true, IsHidden: false },
            Finishes = view.IsHidden ? Array.Empty<string>() : Finishes(view),
            Cost = faceUp ? ManaPips.Of(view.ManaCost) : Array.Empty<CostPip>(),
            Text = faceUp ? new CardText(FrameColor(view), TypeLine(view), RulesText(view), inPlay ? "" : PrintedStat(view)) : Blank,
            Stat = inPlay ? StatInPlay(view) : null,
            Progress = inPlay && view.FinalChapter > 0 ? $"{Roman(view.LoreCounters)}/{Roman(view.FinalChapter)}" : null,
            Counters = inPlay ? Counters(view) : Array.Empty<string>(),
            Marks = inPlay ? Marks(view) : Array.Empty<string>(),
            OtherFace = withOtherFace && faceUp && view.OtherFace is { } other ? Of(other, withOtherFace: false) : null,
            Card = view,
        };
    }

    private static readonly CardText Blank = new(new Color("6d6f75"));

    private static string[] Finishes(CardView view)
    {
        if (!view.Surge && !view.Etched && !view.Fracture && !view.Ripple && !view.Galaxy) return Array.Empty<string>();
        return new[] { (view.Surge, "surge"), (view.Etched, "etched"), (view.Fracture, "fracture"), (view.Ripple, "ripple"), (view.Galaxy, "galaxy") }
            .Where(f => f.Item1).Select(f => f.Item2).ToArray();
    }

    /// <summary>Power/toughness or loyalty as printed (on the battlefield the corner tag shows the current ones instead).</summary>
    private static string PrintedStat(CardView view) =>
        view.Power is { } p && view.Toughness is { } t ? $"{p}/{t}"
        : view.PrintedLoyalty is { } loyalty && (view.Types & CardType.Planeswalker) != 0 ? $"\u25c6 {loyalty}" : "";

    /// <summary>
    /// Creatures on the battlefield always show P/T: gray as printed, green when raised, red when lowered. Damage marked
    /// on it is shown in the same tag: the toughness left, in red. Planeswalkers show their loyalty in the same corner.
    /// </summary>
    private static StatTag? StatInPlay(CardView view)
    {
        var edge = new Color("0b0b0d");
        if (view.Power is not { } power || view.Toughness is not { } toughness)
            return (view.Types & CardType.Planeswalker) != 0 ? new StatTag($"\u25c6 {view.Loyalty}", new Color("5a4a1e"), edge) : null;
        int now = power + toughness, printed = (view.BasePower ?? 0) + (view.BaseToughness ?? 0);
        bool changed = power != view.BasePower || toughness != view.BaseToughness;
        var left = (toughness - view.Damage).ToString();
        if (view.Damage > 0) return new StatTag($"{power}/", new Color("1a1214"), new Color("e0453a"), 2, left, new Color("ff6b5e"));
        return new StatTag($"{power}/", !changed ? new Color("3a3b42") : now >= printed ? new Color("1f7a43") : new Color("a3302a"), edge, Second: left);
    }

    /// <summary>
    /// Only the kinds nothing else shows (+1/+1 and -1/-1 are in the power/toughness, lore in the chapter tag).
    /// </summary>
    private static List<string> Counters(CardView view)
    {
        var counters = new List<string>();
        foreach (var (kind, count) in view.OtherCounters.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (count > 0 && !(kind == nameof(CounterKind.Lore) && view.FinalChapter > 0)) counters.Add($"{kind} \u00d7{count}");
        return counters;
    }

    private static List<string> Marks(CardView view)
    {
        var marks = new List<string>();
        if (view.SummoningSick && (view.Types & CardType.Creature) != 0) marks.Add("zz");
        if (view.AttacksEachCombat) marks.Add("\u2694");
        if (view.Unblockable || view.UnblockableBy.Count > 0) marks.Add("\u2298"); // can't be blocked
        return marks;
    }

    /// <summary>Chapter numbers are written in Roman numerals ("0" before the first lore counter, Arabic past 10).</summary>
    private static string Roman(int n) => n switch
    {
        <= 0 or > 10 => n.ToString(),
        _ => new[] { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X" }[n - 1],
    };

    private static Color FrameColor(CardView view)
    {
        if ((view.Types & CardType.Land) != 0) return new Color("5b4a3a");
        var symbols = ManaPips.Symbols(view.ManaCost).Where(s => s.Length == 1 && "WUBRG".Contains(s[0])).Distinct().ToList();
        if (symbols.Count == 0) symbols = view.Colors.ToList(); // tokens have colors but no mana cost
        if (symbols.Count == 0) return new Color("6d6f75");
        if (symbols.Count > 1) return new Color("b8973a");
        return ManaPips.Colors(symbols[0][0]).Bg.Darkened(0.35f);
    }

    /// <summary>The card's rules text, with its Adventure (or other alternative spell) when the text doesn't include it.</summary>
    private static string RulesText(CardView view)
    {
        var text = view.OracleText ?? "";
        if (view.AdventureName is { } name && !string.IsNullOrEmpty(view.AdventureText) && !text.Contains(view.AdventureText))
            text = $"{text}\n\n{name} {view.AdventureCost} — {view.AdventureKind ?? "Adventure"}\n{view.AdventureText}".Trim();
        return text;
    }

    /// <summary>The type line as printed: supertypes, card types, then subtypes after a dash.</summary>
    public static string TypeLine(CardView view)
    {
        var supertypes = Enum.GetValues<Supertype>().Where(t => t != Supertype.None && (view.Supertypes & t) != 0).Select(t => t.ToString());
        var types = PrintedTypeOrder.Where(t => (view.Types & t) != 0).Select(t => t.ToString());
        var line = string.Join(" ", supertypes.Concat(types));
        return view.Subtypes.Count > 0 ? $"{line} — {string.Join(" ", view.Subtypes)}" : line;
    }

    /// <summary>Card types in the order cards print them ("Kindred Enchantment Artifact Creature").</summary>
    private static readonly CardType[] PrintedTypeOrder =
    {
        CardType.Kindred, CardType.Enchantment, CardType.Artifact, CardType.Land, CardType.Creature,
        CardType.Planeswalker, CardType.Battle, CardType.Instant, CardType.Sorcery,
    };
}
