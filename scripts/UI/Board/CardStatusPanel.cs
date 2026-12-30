// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Cards;
using Arcanum.Engine.Views;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// Shown beside the large card preview: what is different about the card right now compared with what is printed
/// on it (type and color changes, lost or gained abilities, counters, damage, modified power/toughness), plus its
/// state on the battlefield (tapped, attacking, attached, controlled by someone else).
/// </summary>
public partial class CardStatusPanel : VBoxContainer
{
    private static readonly Color Changed = new("f2c14e");
    private static readonly Color Lost = new("ff7a5c");
    private static readonly Color Gained = new("6fd08c");
    private static readonly Color Counter = new("b48cff");
    private static readonly Color State = new("7fb2ff");
    private static readonly Color Neutral = new("a0a1a8");

    public CardStatusPanel()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", 6);
        CustomMinimumSize = new Vector2(260, 0);
    }

    /// <summary>Fills the panel for <paramref name="card"/>; returns false (and hides) when there is nothing to tell.</summary>
    /// <param name="texts">Rules texts shown under the chips (an emblem's, a double-faced card's other face, the card's own on request).</param>
    public bool ShowFor(CardView card, GameView view, IReadOnlyList<(string Title, string Text)>? texts = null)
    {
        foreach (var child in GetChildren()) child.QueueFree();
        if (card.IsHidden) { Visible = false; return false; }
        foreach (var (text, color) in Chips(card, view)) AddChild(Chip(text, color));
        foreach (var (title, text) in texts ?? Array.Empty<(string, string)>()) AddChild(TextChip(title, text));
        Visible = GetChildCount() > 0;
        return Visible;
    }

    private static IEnumerable<(string Text, Color Color)> Chips(CardView c, GameView view)
    {
        string NameOf(Arcanum.Engine.Core.CardId id) => view.FindCard(id)?.Name ?? Loc.T("a permanent");
        string Player(Arcanum.Engine.Core.PlayerId p) => view.Players[p.Value].Name;
        bool onBattlefield = c.Zone == Arcanum.Engine.State.Zone.Battlefield;

        // Characteristics changed by effects.
        if (c.Types != c.PrintedTypes || !SameSet(c.Subtypes, c.PrintedSubtypes))
        {
            yield return (Loc.T($"Is now: {TypeLine(c.Supertypes, c.Types, c.Subtypes, c.Colors)}"), Changed);
            var lostTypes = Enum.GetValues<CardType>().Where(t => t != CardType.None && (c.PrintedTypes & t) != 0 && (c.Types & t) == 0).Select(t => t.ToString()).ToList();
            var lostSubtypes = c.PrintedSubtypes.Where(s => !c.Subtypes.Contains(s, StringComparer.OrdinalIgnoreCase)).ToList();
            if (lostTypes.Count + lostSubtypes.Count > 0) yield return (Loc.T($"No longer: {string.Join(", ", lostTypes.Concat(lostSubtypes))}"), Lost);
            var gainedSubtypes = c.Subtypes.Where(s => !c.PrintedSubtypes.Contains(s, StringComparer.OrdinalIgnoreCase)).ToList();
            var gainedTypes = Enum.GetValues<CardType>().Where(t => t != CardType.None && (c.Types & t) != 0 && (c.PrintedTypes & t) == 0).Select(t => t.ToString()).ToList();
            if (gainedTypes.Count + gainedSubtypes.Count > 0) yield return (Loc.T($"Also: {string.Join(", ", gainedTypes.Concat(gainedSubtypes))}"), Gained);
        }
        if (!SameSet(c.Colors, c.PrintedColors))
            yield return (c.Colors.Count == 0 ? Loc.T($"Colorless (printed {ColorWords(c.PrintedColors)})") : Loc.T($"{ColorWords(c.Colors)} (printed {ColorWords(c.PrintedColors)})"), Changed);
        if (c.LostAllAbilities) yield return (Loc.T("Lost its abilities"), Lost);
        foreach (var keyword in c.Keywords.Where(k => !c.PrintedKeywords.Contains(k))) yield return ($"+ {keyword}", Gained);
        if (!c.LostAllAbilities)
            foreach (var keyword in c.PrintedKeywords.Where(k => !c.Keywords.Contains(k))) yield return (Loc.T($"Lost {keyword}"), Lost);
        foreach (var text in c.GainedAbilityTexts) yield return ($"+ \"{Shorten(text, 90)}\"", Gained);

        // Power and toughness, counters, damage.
        if (c.Power is { } p && c.Toughness is { } t && (p != c.BasePower || t != c.BaseToughness))
            yield return (Loc.T($"{p}/{t} (printed {c.BasePower}/{c.BaseToughness})"), p + t >= (c.BasePower ?? 0) + (c.BaseToughness ?? 0) ? Gained : Lost);
        if (c.PlusOneCounters > 0) yield return (Loc.T($"+1/+1 counters: {c.PlusOneCounters}"), Counter);
        if (c.MinusOneCounters > 0) yield return (Loc.T($"−1/−1 counters: {c.MinusOneCounters}"), Counter);
        if (c.Loyalty > 0) yield return ((c.Types & CardType.Battle) != 0 ? Loc.T($"Defense: {c.Loyalty}") : Loc.T($"Loyalty: {c.Loyalty}"), Counter);
        foreach (var (kind, count) in c.OtherCounters) yield return (Loc.T($"{kind} counters: {count}"), Counter);
        if (c.Damage > 0) yield return (Loc.T($"{c.Damage} damage marked"), Lost);

        // Battlefield state.
        if (onBattlefield)
        {
            if (c.Controller != c.Owner) yield return (Loc.T($"Controlled by {Player(c.Controller)} (owner: {Player(c.Owner)})"), Changed);
            if (c.Tapped) yield return (Loc.T("Tapped"), State);
            if (c.SummoningSick && (c.Types & CardType.Creature) != 0) yield return (Loc.T("Summoning sick: can't attack or use {T} this turn"), Neutral);
            if (view.Attacks.FirstOrDefault(a => a.Attacker == c.Id) is { } attack)
                yield return (Loc.T($"Attacking {(attack.Planeswalker is { } pw ? NameOf(pw) : Player(attack.Defender))}") + (attack.IsBlocked ? " " + Loc.T("(blocked)") : ""), State);
            foreach (var blocked in view.Attacks.Where(a => a.Blockers.Contains(c.Id))) yield return (Loc.T($"Blocking {NameOf(blocked.Attacker)}"), State);
            if (c.AttachedTo is { } host) yield return (Loc.T($"Attached to {NameOf(host)}"), State);
            if (c.Protector is { } protector) yield return (Loc.T($"Protected by {Player(protector)}: creatures can attack it"), State);
            if (c.AttachedToPlayer is { } enchanted) yield return (Loc.T($"Enchanting {Player(enchanted)}"), State);
            var attachments = view.Battlefield.Where(a => a.AttachedTo == c.Id).Select(a => a.Name ?? "?").ToList();
            if (attachments.Count > 0) yield return (Loc.T($"Attached: {string.Join(", ", attachments)}"), State);
            if (c.AttacksEachCombat) yield return (Loc.T("Attacks each combat if able"), Neutral);
            if (c.ClassLevel > 0) yield return (Loc.T($"Level {c.ClassLevel}"), Gained);
            if (c.DoorsUnlocked is { } doors && c.SplitHalves is { Count: 2 } halves)
                for (int d = 0; d < 2; d++) yield return ((doors[d] ? Loc.T($"Unlocked: {halves[d]}") : Loc.T($"Locked: {halves[d]}")), doors[d] ? Gained : Neutral);
            if (c.Prepared) yield return (Loc.T($"Prepared: {Player(c.Controller)} may cast a copy of {c.PrepareName} {c.PrepareCost}"), Gained);
            if (c.UnblockableBy.Count > 0) yield return (Loc.T($"Can't be blocked by {string.Join(", ", c.UnblockableBy.Select(Player))}"), Gained);
        }
        if (c.Merged is { Count: > 1 } merged)
            yield return (Loc.T($"Merged with: {string.Join(", ", merged.Skip(1).Select(m => m.FaceDown ? Loc.T("a face-down card") : m.Name ?? "?"))} (it has their abilities too)"), State);
        if (c.HeldUnder is { } pile && c.Zone != Arcanum.Engine.State.Zone.Exile) yield return (Loc.T($"Merged under {NameOf(pile)}, which has its abilities"), State);
        else if (c.HeldUnder is { } holder) yield return (Loc.T($"Exiled by {NameOf(holder)} until it leaves the battlefield"), State);
        var heldCards = view.Players.SelectMany(p => p.Exile).Where(e => e.HeldUnder == c.Id).Select(e => e.IsHidden ? Loc.T("a face-down card") : e.Name ?? "?").ToList();
        if (heldCards.Count > 0) yield return (Loc.T($"Exiled under it: {string.Join(", ", heldCards)}"), State);
        if (c.ChosenColor is { } color) yield return (Loc.T($"Chosen color: {ColorWords(new[] { color })}"), Neutral);
        if (c.ChosenColors.Count > 0) yield return (Loc.T($"Chosen colors: {ColorWords(c.ChosenColors)}"), Neutral);
        if (c.ChosenType is { } type) yield return (Loc.T($"Chosen type: {type}"), Neutral);
        if (c.IsCommander) yield return (Loc.T("Commander"), Neutral);
        if (c.IsToken) yield return (Loc.T("Token"), Neutral);
    }

    private static bool SameSet(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.Count == b.Count && a.All(x => b.Contains(x, StringComparer.OrdinalIgnoreCase));

    private static string TypeLine(Supertype supertypes, CardType types, IReadOnlyList<string> subtypes, IReadOnlyList<string> colors)
    {
        var words = new List<string>();
        if (colors.Count == 0) words.Add("colorless");
        words.AddRange(Enum.GetValues<Supertype>().Where(s => s != Supertype.None && (supertypes & s) != 0).Select(s => s.ToString().ToLowerInvariant()));
        words.AddRange(Enum.GetValues<CardType>().Where(t => t != CardType.None && (types & t) != 0).Select(t => t.ToString().ToLowerInvariant()));
        var line = string.Join(' ', words);
        line = char.ToUpper(line[0]) + line[1..];
        return subtypes.Count > 0 ? $"{line} — {string.Join(' ', subtypes)}" : line;
    }

    private static string ColorWords(IEnumerable<string> colors) => string.Join("/", colors.Select(c => c switch
    {
        "W" => Loc.T("white"), "U" => Loc.T("blue"), "B" => Loc.T("black"), "R" => Loc.T("red"), "G" => Loc.T("green"), _ => c,
    })) is { Length: > 0 } s ? s : Loc.T("colorless");

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    /// <summary>A card's rules text, wider than a chip so long texts stay readable.</summary>
    private static Control TextChip(string title, string text)
    {
        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        var box = BoardStyle.Box(new Color(0.08f, 0.08f, 0.1f, 0.94f), 8, Neutral, 1);
        box.BorderWidthLeft = 5;
        box.SetContentMarginAll(8);
        box.ContentMarginLeft = 12;
        panel.AddThemeStyleboxOverride("panel", box);
        var lines = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        lines.AddThemeConstantOverride("separation", 4);
        lines.AddChild(BoardStyle.MakeLabel(title, 15, Colors.White, bold: true));
        var body = BoardStyle.MakeLabel(text.Length > 0 ? text : Loc.T("(no rules text)"), 14, new Color("d8d9de"));
        body.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        body.CustomMinimumSize = new Vector2(380, 0);
        lines.AddChild(body);
        panel.AddChild(lines);
        return panel;
    }

    private static Control Chip(string text, Color accent)
    {
        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        var box = BoardStyle.Box(new Color(0.08f, 0.08f, 0.1f, 0.94f), 8, accent, 1);
        box.BorderWidthLeft = 5;
        box.SetContentMarginAll(8);
        box.ContentMarginLeft = 12;
        panel.AddThemeStyleboxOverride("panel", box);
        var label = BoardStyle.MakeLabel(text, 15, accent.Lerp(Colors.White, 0.35f));
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.CustomMinimumSize = new Vector2(240, 0);
        panel.AddChild(label);
        return panel;
    }
}
