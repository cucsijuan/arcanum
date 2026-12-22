// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Limited;
using Arcanum.Net.Protocol;
using Arcanum.Net.Services;

namespace Arcanum.Client;

/// <summary>
/// What the player's Discord profile shows they are doing (when the Discord app runs on this computer and the setting is on):
/// the screen they are on, or the game they play. Screens set it as they open; the game board keeps it up to date.
/// </summary>
public static class Presence
{
    /// <summary>The picture shown with the activity: the game's icon.</summary>
    private const string Icon = "https://raw.githubusercontent.com/cucsijuan/arcanum/main/icon.png";

    private static readonly DiscordPresence Discord = new(Account.DiscordClientId, Icon, "Arcanum");
    private static DiscordActivity? _shown;
    private static bool _listening;

        /// <summary>What the career screens say the player does: the room, the computer, the store, the deck desk.</summary>
    private static string _careerState = Loc.T("In their room");

    /// <summary>The career screen (or the deck desk) says what the player is doing there.</summary>
    public static void ShowCareer(string state)
    {
        _careerState = state;
        Show(new(Loc.T("Career"), state));
    }

    /// <summary>Shows <paramref name="activity"/> (null shows nothing).</summary>
    public static void Show(DiscordActivity? activity)
    {
        if (!_listening)
        {
            _listening = true;
            Settings.Changed += Push;
        }
        _shown = activity;
        Push();
    }

    /// <summary>The activity for a screen that just opened (the game board shows its own).</summary>
    public static void ShowScreen(string scene)
    {
        var app = App.Instance;
        DiscordActivity? activity = scene switch
        {
            App.PlaySetupScene => new(Loc.T("Choosing a game")),
            App.DeckBuilderScene => new(Loc.T("Building a deck")),
            App.LimitedScene => new(app.Limited.Current?.Mode == LimitedMode.Sealed ? Loc.T("Sealed event") : Loc.T("Draft")),
            App.OnlineScene => Lobby(app.Online.Lobby?.State),
            App.CareerScene or App.DeckDeskScene => new(Loc.T("Career"), _careerState),
            App.EventScene => new(Loc.T("Career"), app.Career.CurrentEvent() is ({ } spec, _, _) ? Loc.Content(spec.Name) : Loc.T("At an event")),
            _ when GameScreens.IsBoard(scene) => _shown, // the board says which game once it starts
            _ => new(Loc.T("In the menus")),
        };
        Show(activity);
    }

    private static DiscordActivity Lobby(LobbyState? lobby) =>
        lobby is null
            ? new(Loc.T("Online"), Loc.T("Looking for a game"))
            : new(Loc.T("Online"), lobby.Commander ? Loc.T("Commander lobby") : Loc.T("In a lobby"));

    public static void Stop() => Discord.Dispose();

    private static void Push() => Discord.Set(Settings.Current.DiscordActivity ? _shown : null);
}
