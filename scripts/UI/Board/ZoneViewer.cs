// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Core;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// Every card in one player's graveyard or exile, opened by clicking that pile. Cards that can be used right now
/// (cast from exile after an Adventure, flashback, graveyard abilities, targets) are highlighted and act on click.
/// Also shows the tokens of one stack on the battlefield one by one, to pick which of them to target, and another
/// player's hand while the compact board keeps it out of sight.
/// </summary>
public partial class ZoneViewer : CardsViewer
{
    /// <summary>Whose zone is shown, and which one.</summary>
    public PlayerId Player { get; private set; }
    public Zone Zone { get; private set; }

    /// <summary>The tokens of a battlefield stack being shown instead of a zone; null when showing a zone.</summary>
    public IReadOnlyList<CardId>? Pile { get; private set; }

    public void Open(PlayerId player, Zone zone)
    {
        Player = player;
        Zone = zone;
        Pile = null;
        Visible = true;
    }

    /// <summary>Shows each token of one stack on the battlefield, so one of them can be picked.</summary>
    public void OpenPile(PlayerId controller, IReadOnlyList<CardId> tokens)
    {
        Player = controller;
        Zone = Zone.Battlefield;
        Pile = tokens;
        Visible = true;
    }

    public override void Close()
    {
        Pile = null;
        base.Close();
    }

    /// <param name="usable">Cards that do something when clicked now (highlighted).</param>
    /// <param name="selected">Cards already chosen in the current choice.</param>
    /// <param name="closeText">The close button's text ("Back" while picking among several piles).</param>
    public void Refresh(GameView view, Func<CardId, bool> usable, Func<CardId, bool> selected, string? closeText = null)
    {
        if (!Visible) return;
        var owner = view.Players[Player.Value];
        List<CardView> cards;
        string title, hint;
        if (Pile is { } pile)
        {
            cards = pile.Select(view.FindCard).OfType<CardView>().Where(c => c.Zone == Zone.Battlefield).ToList();
            if (cards.Count == 0) { Close(); return; } // the tokens are gone
            title = Loc.T($"{cards[0].Name} tokens of {owner.Name} ({cards.Count})");
            hint = Loc.T("Click the token to target.");
        }
        else if (Zone == Zone.Hand)
        {
            // Another player's hand: face down, but for the cards revealed to this screen.
            cards = owner.Hand.ToList();
            title = Loc.T($"Hand of {owner.Name} ({cards.Count})");
            int usableNow = cards.Count(c => usable(c.Id));
            hint = cards.Count == 0 ? Loc.T("Empty.")
                : usableNow > 0 ? Loc.T($"Highlighted cards can be chosen now ({usableNow}): click one.")
                : cards.All(c => c.IsHidden) ? Loc.T("Its cards are hidden.") : Loc.T("Hover a revealed card to see it large.");
        }
        else
        {
            cards = (Zone == Zone.Graveyard ? owner.Graveyard : owner.Exile).Reverse().ToList(); // most recent first
            title = Zone == Zone.Graveyard ? Loc.T($"Graveyard of {owner.Name} ({cards.Count})") : Loc.T($"Exile of {owner.Name} ({cards.Count})");
            int playable = cards.Count(c => usable(c.Id));
            hint = cards.Count == 0 ? Loc.T("Empty.")
                : playable > 0 ? Loc.T($"Highlighted cards can be used now ({playable}): click one.")
                : Loc.T("Most recent first. Hover a card to see it large.");
        }
        Show(title, hint, cards.Select(ClassicFaces.Of).ToList(), id => usable(new CardId(id)), id => selected(new CardId(id)), closeText);
    }
}
