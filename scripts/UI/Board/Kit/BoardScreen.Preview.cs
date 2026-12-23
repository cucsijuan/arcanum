// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// The large preview of the card pointed at. With a mouse it follows the pointer; touch screens have no pointer hovering
/// over a card, so a touch picks the card and shows it until the next touch (touching anything else puts it away); with a
/// controller it shows the focused card. What a touch or click on a card does is the game's board's own.
/// </summary>
public abstract partial class BoardScreen
{
    protected readonly CardNode _preview = new();
    protected bool _previewOtherFace;
    protected readonly Label _previewHint = new();
    /// <summary>Under the preview with a controller: the buttons that show its rules text and flip a double-faced card.</summary>
    protected readonly Control _previewPadHint = new();

    /// <summary>The card the preview was opened for, and the one it shows (see <see cref="RealFace"/>).</summary>
    protected CardFace? _previewCard, _previewShown;

    // ---------------------------------------------------------------- what the game's board says

    /// <summary>Whether this screen may see the card large.</summary>
    protected virtual bool CanPreview(CardFace card) => card.FaceUp;

    /// <summary>The card to show large for this one (a card lying face down that this player may look at).</summary>
    protected virtual CardFace RealFace(CardFace card) => card;

    /// <summary>Where the preview of a card on the table goes: at the left, unless the game's board keeps something there.</summary>
    protected virtual Vector2 PreviewPlace(CardNode node) => new(16, (Size.Y - BoardStyle.PreviewSize.Y) / 2);

    /// <summary>The board writes a card's text beside its preview when asked to (<see cref="ShowBesidePreview"/>).</summary>
    protected virtual bool WritesCardText => true;

    /// <summary>The preview was opened for another card.</summary>
    protected virtual void PreviewOpened() { }

    /// <summary>What to say beside the preview (what changed about the card, its rules text).</summary>
    /// <param name="card">The card as it is on the table.</param>
    /// <param name="shown">The card shown large.</param>
    /// <param name="otherFace">Its other face is up.</param>
    /// <param name="withText">The player wants its rules text too.</param>
    protected virtual void ShowBesidePreview(CardFace card, CardFace shown, bool otherFace, bool withText) { }

    protected virtual void HideBesidePreview() { }

    /// <summary>The player is looking at a group of cards over the table: the preview stays while things happen on it.</summary>
    protected virtual bool LooksAtCards => false;

    // ----------------------------------------------------------------

    protected void BuildPreview()
    {
        // Hover preview on the left edge.
        _preview.MouseFilter = MouseFilterEnum.Ignore;
        _preview.SharpImage = true;
        _preview.ShowCounterBadge = false;
        _preview.Size = BoardStyle.PreviewSize;
        _preview.Visible = false;
        _preview.ZIndex = BoardStyle.Z.Preview;
        AddChild(_preview);
        _previewHint.MouseFilter = MouseFilterEnum.Ignore;
        _previewHint.HorizontalAlignment = HorizontalAlignment.Center;
        _previewHint.AddThemeFontSizeOverride("font_size", 13);
        _previewHint.AddThemeColorOverride("font_color", BoardStyle.Text);
        _previewHint.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0));
        _previewHint.AddThemeConstantOverride("outline_size", 4);
        _previewHint.Visible = false;
        _previewHint.ZIndex = BoardStyle.Z.Preview;
        AddChild(_previewHint);
        _previewPadHint.MouseFilter = MouseFilterEnum.Ignore;
        _previewPadHint.Visible = false;
        _previewPadHint.ZIndex = BoardStyle.Z.Preview;
        AddChild(_previewPadHint);
    }

    protected void ShowPreview(CardNode node)
    {
        if (node.Face is not { } face || !CanPreview(face)) return;
        ShowPreview(face, node, PreviewPlace(node));
    }

    /// <param name="foil">The card on the table whose foil shine the preview mirrors, if any.</param>
    protected void ShowPreview(CardFace card, CardNode? foil, Vector2 position)
    {
        _previewFromLog = false;
        _previewCard = card;
        _preview.MirrorFoil(foil); // a foil card shines on the preview as it does under the pointer
        _previewShown = RealFace(card);
        _previewOtherFace = false;
        _preview.Position = position; // first: the hint and the panel beside it follow it
        ShowPreviewFace();
        _preview.Visible = true;
        PreviewOpened();
    }

    protected void HidePreview(CardNode node)
    {
        _preview.MirrorFoil(null);
        _previewFromLog = false;
        _preview.Visible = false;
        HideBesidePreview();
        _previewHint.Visible = false;
        _previewPadHint.Visible = false;
        _previewShown = null;
    }

    /// <summary>
    /// The previewed card with the face that's up, or its other face once flipped (a double-faced card: players who may see
    /// it may look at both sides). A hint under the preview says the card has another face and how to see it.
    /// </summary>
    protected void ShowPreviewFace()
    {
        if (_previewShown is not { } view) return;
        _preview.Setup(_previewOtherFace && view.OtherFace is { } other ? other : view, showCostPips: false);
        if (_previewCard is { } card) ShowBesidePreview(card, view, _previewOtherFace, _previewShowsText);
        // With a controller: its buttons, drawn as the controller's keys. Else the keys, which need a keyboard: on the
        // handheld layout only a double-faced card's other face is said (in the panel).
        bool pad = Arcanum.UI.PadFocus.UsingButtons;
        bool hints = WritesCardText || view.OtherFace is not null;
        _previewPadHint.Visible = pad && hints;
        _previewHint.Visible = !_compact && !pad && hints;
        if (!hints) return;
        if (pad)
        {
            foreach (var child in _previewPadHint.GetChildren()) child.QueueFree();
            var keys = new List<(string, string)>();
            if (WritesCardText) keys.Add(("−", _previewShowsText ? Loc.T("Hide text") : Loc.T("Rules text")));
            if (view.OtherFace is not null) keys.Add(("R", _previewOtherFace ? Loc.T("Flip back") : Loc.T("Other face")));
            var bar = Arcanum.UI.RoundStyle.HintBar(keys.ToArray());
            _previewPadHint.AddChild(bar);
            _previewPadHint.Size = new Vector2(_preview.Size.X, 28);
            // Under the preview; on the handheld layout over it (under it are the player's name and life).
            bool below = !_compact;
            _previewPadHint.Position = _preview.Position + new Vector2(0, below ? _preview.Size.Y + 6 : -34);
            bar.SetAnchorsPreset(LayoutPreset.FullRect);
            return;
        }
        if (_compact) return;
        if (!WritesCardText) _previewHint.Text = _previewOtherFace ? Loc.T("[F] flip back") : Loc.T("[F] see the other face");
        var textKey = _previewShowsText ? Loc.T("[T] hide text") : Loc.T("[T] show text");
        if (WritesCardText) _previewHint.Text = view.OtherFace is null ? textKey
            : _previewOtherFace ? Loc.T($"Other face of {view.Name} — [F] flip back · {textKey}") : Loc.T($"Double-faced — [F] see the other face · {textKey}");
        _previewHint.Size = new Vector2(_preview.Size.X, 20);
        _previewHint.Position = _preview.Position + new Vector2(0, _preview.Size.Y + 4);
    }

    /// <summary>The card's own rules text beside the preview ([T], kept for later previews): for art that can't be read.</summary>
    protected bool _previewShowsText;

    /// <summary>The last input came from a touch screen (a mouse moving switches back).</summary>
    protected bool _touch;

    /// <summary>The card the last touch picked.</summary>
    protected CardNode? _touchPick;

    /// <summary>The current touch landed on a card (otherwise the preview goes away when it ends).</summary>
    protected bool _touchOnCard;

    /// <summary>Mouse events made from touches carry this device id.</summary>
    protected const int EmulatedMouse = -1;

    protected void TrackPointer(InputEvent @event)
    {
        switch (@event)
        {
            // The engine hands out the click it makes from a touch before the touch itself, so the click is where a touch
            // is first seen (before the card under it gets the click).
            case InputEventMouseButton { Device: EmulatedMouse, Pressed: true }:
                _touch = true;
                _touchOnCard = false;
                Callable.From(PutPreviewAwayIfMissed).CallDeferred();
                break;
            case InputEventScreenTouch { Pressed: true }:
                _touch = true;
                break;
            case InputEventMouseMotion { Device: not EmulatedMouse }:
                _touch = false;
                break;
        }
    }

    /// <summary>A touch that didn't land on a card puts the picked card and its preview away.</summary>
    protected void PutPreviewAwayIfMissed()
    {
        if (_touchOnCard) return;
        _touchPick = null;
        HidePreview(_preview);
    }

    /// <summary>
    /// With a mouse, a card on the table shows in the preview while the pointer is over it. Touched, only the touch picks
    /// what shows (cards moving under a resting finger, e.g. an attacker going back to its place, don't take its place).
    /// </summary>
    protected void HoverStarted(CardNode node)
    {
        // Reached with a controller's arrows, a card shows in the preview at once (the confirm button then acts on it); not
        // when it got the focus by itself (the card focused before was played, or left the table).
        if (FocusedWithButtons(node) ? node.IsHovered || Arcanum.UI.PadFocus.MovedByArrow : !_touch) ShowPreview(node);
    }

    /// <summary>With a mouse, the preview goes away when the pointer leaves the card; touched, it stays until the next touch.</summary>
    protected void HoverEnded(CardNode node)
    {
        if (!_touch || Arcanum.UI.PadFocus.UsingButtons) HidePreview(node);
    }

    protected static bool FocusedWithButtons(CardNode node) => Arcanum.UI.PadFocus.UsingButtons && node.HasFocus();

    /// <summary>
    /// The back button, on a card focused with a controller's arrows, puts its preview away (moving to another card shows
    /// that one); true if it did.
    /// </summary>
    protected bool PutPadPreviewAway()
    {
        if (!_preview.Visible || GetViewport().GuiGetFocusOwner() is not CardNode node || !FocusedWithButtons(node)) return false;
        _touchPick = null;
        HidePreview(_preview);
        return true;
    }

    /// <summary>The preview shows a card a button or a touch chose: no pointer rests on it to take it away by leaving.</summary>
    protected bool PreviewStays => _touch || Arcanum.UI.PadFocus.UsingButtons;

    /// <summary>Something happens on the table (an announcement, a spell or ability on the stack): a preview left open makes way for it.</summary>
    protected void PreviewGivesWay()
    {
        if (!_preview.Visible || !PreviewStays || LooksAtCards) return;
        _touchPick = null;
        HidePreview(_preview);
    }
}
