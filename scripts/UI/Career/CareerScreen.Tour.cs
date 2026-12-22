// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Career;
using Arcanum.UI.Menu;
using Godot;

namespace Arcanum.UI.Career;

/// <summary>
/// The store owner's guided tour of a new career (the module's <see cref="CareerContent.Tour"/>): the mailbox, the
/// store's website, the room and the store, each step going where it shows. Seen or skipped, it isn't offered again on
/// this device for that career.
/// </summary>
public partial class CareerScreen
{
    private const string WelcomeTour = "welcome";

    private static string TourKey(string tour) => $"{State.Seed}:{tour}";

    private static bool TourSeen(string tour) => Settings.Current.CareerTours.Contains(TourKey(tour));

    private static void MarkTour(string tour)
    {
        if (TourSeen(tour)) return;
        Settings.Current.CareerTours = Settings.Current.CareerTours.Append(TourKey(tour)).ToArray();
        Settings.Save();
    }

    /// <summary>A career started elsewhere (or before the tour existed): the owner offers it once.</summary>
    private void OfferTour()
    {
        if (!Career.HasCareer || TourSeen(WelcomeTour)) return;
        var owner = World.Content.Mail.Owner;
        MenuKit.Modal(this, owner, Loc.T($"Hi! Want me to show you around? It takes a minute: the computer, your room and the store."), null,
            (Loc.T("Not now"), () => MarkTour(WelcomeTour)), (Loc.T("Show me around"), StartTour));
    }

    private void StartTour()
    {
        if (!Career.HasCareer) return;
        var steps = World.Content.Tour.Select(TourStep).OfType<CareerGuide.Step>().ToList();
        // Testing: ARCANUM_TOUR_STEP=<n> starts the tour at its step n (from 1).
        if (int.TryParse(OS.GetEnvironment("ARCANUM_TOUR_STEP"), out int from) && from > 1) steps = steps.Skip(Math.Min(from - 1, steps.Count - 1)).ToList();
        if (steps.Count == 0) return;
        CloseNote();
        AddChild(new CareerGuide(World.Content.Mail.Owner, Picture("owner.png"), steps, () =>
        {
            MarkTour(WelcomeTour);
            ShowPlace(Place.Room);
            OpenWeb(WebPage.Matches);
        }));
    }

    /// <summary>A step of the module's tour on this screen; null for a target there is nothing of (the market before it opens).</summary>
    private CareerGuide.Step? TourStep(GuideStep step)
    {
        var text = Fill(step.Text);
        var parts = step.Target.Split(':', 2);
        var what = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
        switch (parts[0].ToLowerInvariant())
        {
            case "":
                return new CareerGuide.Step(text, () => null);
            case "mail":
                return new CareerGuide.Step(text, () => Marked("tab:mail"), () => ShowOnComputer(Site.Mail, null));
            case "tab" when what == "mart":
                if (!CareerMart.Open(World, Today)) return null;
                return new CareerGuide.Step(text, () => Marked("tab:mart"), () => ShowOnComputer(Site.Mart, null));
            case "tab" when what is "mail" or "store":
                return new CareerGuide.Step(text, () => Marked("tab:" + what), () => ShowOnComputer(what == "mail" ? Site.Mail : Site.Store, null));
            case "web" when Enum.TryParse<WebPage>(what, true, out var page):
                return new CareerGuide.Step(text, () => Marked("web:" + what), () => ShowOnComputer(Site.Store, page));
            case "room":
                return new CareerGuide.Step(text, () => SpotRect(_room, what), () => ShowPlace(Place.Room));
            case "store":
                return new CareerGuide.Step(text, () => SpotRect(_store, what), () => ShowPlace(Place.Store));
            default:
                GD.PushWarning($"Career tour: unknown target \"{step.Target}\".");
                return null;
        }
    }

    private Rect2? Marked(string id) =>
        _web is not null && _marks.TryGetValue(id, out var control) && IsInstanceValid(control) && control.IsInsideTree() && !control.IsQueuedForDeletion()
            ? control.GetGlobalRect() : null;

    private static Rect2? SpotRect(ArtScene scene, string id) => id.Length > 0 && scene.Visible && scene.Spot(id) is { } spot ? scene.ScreenRect(spot) : null;

    /// <summary>The computer open (in the room) on a site, and on a page of the store's website.</summary>
    private void ShowOnComputer(Site site, WebPage? page)
    {
        if (_place != Place.Room) GoTo(Place.Room);
        _site = site;
        _mailOpen = null;
        _forumThread = null;
        if (page is { } p) _webPage = p;
        if (site == Site.Mail) OpenWeb(WebPage.Matches);
        else OpenWeb(_webPage == WebPage.Matches ? WebPage.Forum : _webPage);
    }

    /// <summary>A place with nothing open over it.</summary>
    private void ShowPlace(Place place)
    {
        CloseNote();
        if (_web is not null) CloseWeb();
        if (_place != place) GoTo(place);
    }
}
