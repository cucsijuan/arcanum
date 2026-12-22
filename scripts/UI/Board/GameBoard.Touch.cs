// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.Rules;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// What a touch on a card does (see <see cref="BoardScreen"/> for its preview). While the player has priority, the first
/// touch only picks the card and touching it again does what clicking it does (plays it, taps a land for mana, uses its
/// ability), and so does every touch after that while it stays picked; a card in the hand is also played by sliding it out
/// of the hand. Any other choice, one a touch can take back (attackers, blockers, damage, mana to pay with, cards or
/// targets to pick), happens at the first touch, which shows the card too.
/// </summary>
public partial class GameBoard
{
    /// <summary>What the preview's card and the table were like when last looked at (see <see cref="CheckPreview"/>).</summary>
    private Arcanum.Engine.State.Zone? _previewZone;
    private (int Count, int Top, int Turn) _previewTable;

    /// <summary>
    /// With the board drawn again: the preview goes away when its card has moved to another zone, and a preview left open
    /// (<see cref="PreviewStays"/>) when something new is on top of the stack or the turn has changed.
    /// </summary>
    private void CheckPreview(Arcanum.Engine.Views.GameView view)
    {
        var table = (view.Stack.Count, view.Stack.Count > 0 ? view.Stack[^1].Id : 0, view.TurnNumber);
        bool stackGrew = table.Count > _previewTable.Count || table.Count == _previewTable.Count && table.Item2 != _previewTable.Top;
        if (stackGrew || table.TurnNumber != _previewTable.Turn) PreviewGivesWay();
        _previewTable = table;
        if (_preview.Visible && _previewZone is { } zone && _previewShown is { } shown && view.FindCard(new CardId(shown.Id))?.Zone != zone)
        {
            _touchPick = null;
            HidePreview(_preview);
        }
    }

    /// <summary>
    /// Whether a touch on this card does what a click does now; otherwise it only picks the card and shows it (a card in
    /// the hand can then be slid out to play it).
    /// </summary>
    private bool TouchActs(CardNode node)
    {
        _touchOnCard = true;
        var decision = _session.CurrentDecision;
        bool again = ReferenceEquals(node, _touchPick);
        _touchPick = node;
        ShowPreview(node);
        // Choices a touch can take back (attackers, blockers, damage, mana to tap, cards or targets to pick) happen at the
        // first touch; playing a card or using an ability waits for the second.
        if (again || decision is not (null or PriorityDecision)) return true;
        if (decision is PriorityDecision p && node.View() is { Zone: Arcanum.Engine.State.Zone.Hand } card
            && SourceActions(p, node.CardId()) is [var only and (PlayLand or CastSpell)])
            _drag = new DragState
            {
                Node = node, Area = AreaOf(card.Owner), Start = GetGlobalMousePosition(), Decision = p, Action = only, PlaysOnRelease = false,
            };
        return false;
    }
}
