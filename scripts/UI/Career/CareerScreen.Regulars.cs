// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Career;
using Arcanum.Data.Decks;
using Godot;

namespace Arcanum.UI.Career;

/// <summary>
/// The store's regulars: who is at the store these weeks, and what the player has learned of each one by playing them
/// (how well they play, how they like to play, the record against them, the decks they brought and the cards those use).
/// </summary>
public partial class CareerScreen
{
    /// <summary>How well someone plays, as stars (1 to 5).</summary>
    public static string LevelStars(int level) => new string('★', Math.Clamp(level, 1, 5)) + new string('☆', 5 - Math.Clamp(level, 1, 5));

    /// <summary>A level in words.</summary>
    public static string LevelName(int level) => Math.Clamp(level, 1, 5) switch
    {
        1 => Loc.T("newcomer"), 2 => Loc.T("casual player"), 3 => Loc.T("solid player"), 4 => Loc.T("strong player"), _ => Loc.T("top player"),
    };

    private void RegularsPage(VBoxContainer page)
    {
        var day = Today;
        var there = CareerRules.AtTheStore(State, World, day).Select(o => o.Id).ToHashSet();
        int tier = CareerRules.Tier(State, World);
        var intro = Loc.T("The people who play at the store. You learn how someone plays by playing them: in daily matches, practice, ante games and events.");
        if (CareerRules.NextLineupChange(World, day) is { } change)
            intro += " " + Loc.T($"Some regulars come and go; the next change is on {change:dddd, MMMM d}.");
        page.AddChild(CareerStyle.Text(intro, 19, CareerStyle.InkDim, wrap: true));
        var ordered = World.Content.Opponents
            .OrderBy(o => there.Contains(o.Id) ? 0 : 1)
            .ThenByDescending(o => State.Regulars.TryGetValue(o.Id, out var r) ? r.Wins + r.Losses : 0)
            .ThenBy(o => o.Name, StringComparer.Ordinal);
        // The list scrolls inside the page (it is long), so the page keeps the size of the others instead of being shrunk to fit.
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 10);
        foreach (var regular in ordered) RegularBlock(list, regular, there.Contains(regular.Id), regular.Tier <= tier);
        page.AddChild(Scrolled(list));
    }

    private void RegularBlock(VBoxContainer page, OpponentSpec regular, bool atTheStore, bool reachable)
    {
        var block = new VBoxContainer();
        block.AddThemeConstantOverride("separation", 4);
        page.AddChild(block);
        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 14);
        block.AddChild(head);
        State.Regulars.TryGetValue(regular.Id, out var met);
        bool known = met is not null;
        head.AddChild(CareerStyle.Text(regular.Name, 24, atTheStore ? CareerStyle.Ink : CareerStyle.InkDim));
        if (known) head.AddChild(CareerStyle.Text($"{LevelStars(regular.Level)}  {LevelName(regular.Level)}", 20, CareerStyle.TitleBar));
        var tags = new List<string>();
        if (regular.Rival) tags.Add(Loc.T("rival"));
        if (!atTheStore) tags.Add(Loc.T("away for now"));
        else if (!reachable) tags.Add(Loc.T($"plays you once you're a {Loc.Content(World.Content.Tiers[Math.Min(regular.Tier, World.Content.Tiers.Count - 1)].Name)}"));
        if (tags.Count > 0) head.AddChild(CareerStyle.Text("(" + string.Join(", ", tags) + ")", 18, CareerStyle.InkDim));
        if (met is null)
        {
            block.AddChild(CareerStyle.Text(Loc.T("You haven't played them yet."), 18, CareerStyle.InkDim));
            block.AddChild(new HSeparator());
            return;
        }
        block.AddChild(CareerStyle.Text(Loc.Content(regular.Style) + "  " + Loc.T($"You're {met.Wins}-{met.Losses} against them."), 19, CareerStyle.Ink, wrap: true));
        var decks = met.Decks.Where(d => d != "draft").Select(d => (Name: d, List: World.Deck(d))).ToList();
        if (decks.Count > 0)
        {
            block.AddChild(CareerStyle.Text(Loc.T("Decks you've seen: ") + string.Join(", ", decks.Select(d => DeckColors(d.List)).Distinct()) + ".", 18, CareerStyle.InkDim, wrap: true));
            // The cards they play most across those decks (lands aside), the most copies first.
            var cards = decks.SelectMany(d => d.List.Main)
                .Where(e => !World.IsBasicLand(e.Name) && World.Cards.Find(e.Name) is { } c && (c.Types & Arcanum.Engine.Cards.CardType.Land) == 0)
                .GroupBy(e => e.Name).Select(g => (Name: g.Key, Copies: g.Sum(e => e.Count)))
                .OrderByDescending(c => c.Copies).ThenBy(c => c.Name, StringComparer.Ordinal).Take(8).ToList();
            var row = new HFlowContainer();
            row.AddThemeConstantOverride("h_separation", 12);
            row.AddChild(CareerStyle.Text(Loc.T("They like:"), 18, CareerStyle.InkDim));
            foreach (var (name, _) in cards)
            {
                var link = CareerStyle.LinkButton(name, size: 18);
                if (Cards.Find(name) is { } entry)
                {
                    var definition = entry.Definition;
                    link.MouseEntered += () => ShowPreview(definition, link);
                    link.FocusEntered += () => ShowPreview(definition, link);
                    link.MouseExited += () => _preview.Visible = false;
                    link.FocusExited += () => _preview.Visible = false;
                }
                row.AddChild(link);
            }
            block.AddChild(row);
        }
        else if (met.Decks.Contains("draft")) block.AddChild(CareerStyle.Text(Loc.T("You've only met them at drafts."), 18, CareerStyle.InkDim));
        block.AddChild(new HSeparator());
    }
}
