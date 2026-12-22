// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// What the online screens offer when they open: signing in (Discord or Google) to play on the internet (once per session when
/// declined; the local network works without it, and the settings sign in too).
/// </summary>
public static class OnlinePrompts
{
    private static bool _accountDeclined;
    private static OnlineService Online => App.Instance.Online;

    /// <summary>Offers the sign-in when the internet needs it; <paramref name="status"/> tells how it goes.</summary>
    public static void OfferAccount(Control screen, Action rebuild, Action<string> status)
    {
        if (!Online.NeedsAccount || _accountDeclined || Online.IsActive || OS.GetEnvironment("ARCANUM_ONLINE_HOST").Length > 0
            || OS.GetEnvironment("ARCANUM_ONLINE_JOIN").Length > 0 || OS.GetEnvironment("ARCANUM_ONLINE_CODE").Length > 0) return;
        MenuKit.Modal(screen, Loc.T("Play on the internet"),
            Loc.T("Sign in to host and join games on the internet. Your player follows your account to any device; the game only " +
            "learns your account's id and name there, never your email. Games on the local network don't need it."), null,
            (Loc.T("Local network only"), () => _accountDeclined = true),
            (Loc.T("Sign in with Google"), () => SignIn(screen, SignInProvider.Google, rebuild, status)),
            (Loc.T("Sign in with Discord"), () => SignIn(screen, SignInProvider.Discord, rebuild, status)));
    }

    public static async void SignIn(Control screen, SignInProvider provider, Action rebuild, Action<string> status)
    {
        status(Account.HasBrowser ? Loc.T($"Waiting for {Account.NameOf(provider)} in your browser…") : Loc.T("Waiting for the sign-in on your phone or computer…"));
        try
        {
            using var cancel = new CancellationTokenSource(AccountFlow.Patience);
            var said = await AccountFlow.SignInAsync(screen, provider, cancel, rebuild);
            if (!GodotObject.IsInstanceValid(screen)) return;
            status(said);
            Online.SignIn(Settings.PlayerName);
        }
        catch (OperationCanceledException)
        {
            if (GodotObject.IsInstanceValid(screen)) status(Loc.T("Not signed in; you can sign in from the settings."));
        }
        catch (Exception e)
        {
            if (GodotObject.IsInstanceValid(screen)) status(AccountFlow.Failure(e));
        }
    }
}
