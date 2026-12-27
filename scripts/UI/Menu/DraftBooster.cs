// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// The booster a player opens at the start of each round of a draft, over a pick screen: it opens in 3D
/// (<see cref="BoosterOpening"/>), then its cards fly out of it to their places, face down, and turn over.
/// The screen calls <see cref="Update"/> each time it draws a pick.
/// </summary>
/// <param name="screen">The pick screen the booster is shown over.</param>
/// <param name="showPreview">Shows a card large: it was pointed at or focused while still face down.</param>
/// <param name="clickThrough">Controls of the screen that stay usable while the booster is closed.</param>
public sealed class DraftBooster(Control screen, Action<CardNode> showPreview, params Control[] clickThrough)
{
    private BoosterOpening? _opening;

    /// <summary>The round of the last booster put on screen, so each opens once.</summary>
    private string? _round;

    /// <summary>The cards that come out of the booster being opened (the pick screen's latest ones).</summary>
    private List<CardNode> _cards = new();
    private bool _torn;

    /// <summary>A booster is on screen and hasn't torn open yet.</summary>
    public bool IsClosed => GodotObject.IsInstanceValid(_opening) && !_torn;

    /// <summary>The round of the last booster opened (null: none, or it is still closed). Set to go on after coming back to the screen.</summary>
    public string? OpenedRound
    {
        get => IsClosed ? null : _round;
        set => _round = value;
    }

    /// <summary>
    /// The pick screen was drawn. The first pick of a round is from the booster this player opens: it opens on screen
    /// first. Redrawn while the pack is still closed (an online update), the new cards wait in it too; once the pick has
    /// moved on (time ran out), the pack goes away.
    /// </summary>
    /// <param name="round">Names the event and its round ("event:2").</param>
    /// <param name="source">What the event's boosters are ("set:abc", a cube).</param>
    public void Update(string round, string source, bool firstPick, List<CardNode> cards)
    {
        if (IsClosed)
        {
            if (firstPick && _round == round) WaitInPack(cards);
            else Close();
        }
        else if (firstPick && _round != round && Settings.Current.BoosterOpening != "skip" && BoosterOpening.Available)
        {
            _round = round;
            Open(round, source, cards);
        }
    }

    /// <summary>Takes the booster off the screen, opened or not.</summary>
    public void Close()
    {
        if (GodotObject.IsInstanceValid(_opening)) _opening!.QueueFree();
        _opening = null;
    }

    private void Open(string round, string source, List<CardNode> cards)
    {
        Close(); // (the last one may still be falling away)
        var set = source.StartsWith("set:") ? App.Instance.Module?.LoadSets().FirstOrDefault(s => "set:" + s.Code == source) : null;
        // Each round's booster has another of the set's pictures; the event says which comes first.
        int end = round.LastIndexOf(':');
        int look = round[..Math.Max(end, 0)].Sum(c => c) + (int.TryParse(round[(end + 1)..], out int number) ? number : 0);
        var opening = new BoosterOpening(set?.PackImageOf(look), set?.PackImageSeals ?? (0.07, 0.06), set?.Name ?? "Booster",
            automatic: Settings.Current.BoosterOpening == "auto");
        _torn = false;
        WaitInPack(cards);
        opening.Opened += from =>
        {
            _torn = true;
            Deal(from);
        };
        opening.ClickThrough.AddRange(clickThrough);
        // The buttons go to the first card once the pack is gone.
        opening.TreeExited += () => Callable.From(() =>
        {
            if (_cards.FirstOrDefault() is { } card && GodotObject.IsInstanceValid(card) && card.IsInsideTree()) PadFocus.Prefer(card);
        }).CallDeferred();
        screen.AddChild(opening);
        _opening = opening;
    }

    private void WaitInPack(List<CardNode> cards)
    {
        _cards = cards;
        foreach (var card in cards)
        {
            card.Modulate = Colors.Transparent;
            ShowMarks(card, false);
        }
    }

    /// <summary>What else is on a card's tile (its grade) shows only once the card is seen.</summary>
    private static void ShowMarks(CardNode card, bool visible)
    {
        foreach (var mark in card.GetParent().GetChildren().OfType<Control>())
            if (mark != card) mark.Visible = visible;
    }

    private void Deal(Vector2 from)
    {
        for (int i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            if (!GodotObject.IsInstanceValid(card) || card.Face is not { } face) continue;
            card.MouseFilter = Control.MouseFilterEnum.Ignore; // not to be picked before it is seen
            var place = card.Position;
            card.Position = card.GetParent<Control>().GetGlobalTransform().AffineInverse() * from - card.Size / 2;
            card.Scale = new Vector2(0.4f, 0.4f);
            card.Setup(face with { FaceUp = false }, showCostPips: false);
            var deal = card.CreateTween();
            deal.TweenInterval(i * 0.05);
            deal.TweenCallback(Callable.From(() => card.Modulate = Colors.White));
            deal.TweenProperty(card, "position", place, 0.45).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            deal.Parallel().TweenProperty(card, "scale", Vector2.One, 0.45).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            deal.TweenProperty(card, "scale:x", 0f, 0.09);
            deal.TweenCallback(Callable.From(() => card.Setup(face, showCostPips: false)));
            deal.TweenProperty(card, "scale:x", 1f, 0.09);
            deal.TweenCallback(Callable.From(() =>
            {
                card.MouseFilter = Control.MouseFilterEnum.Stop;
                ShowMarks(card, true);
                if (card.IsPadFocused || card.IsHovered) showPreview(card); // focused face down
            }));
        }
    }
}
