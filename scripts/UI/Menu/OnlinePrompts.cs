// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// What the online screens offer when they open: signing in with Discord to play on the internet (once per session when
/// declined; the local network works without it, and the settings sign in too).
/// </summary>
public static class OnlinePrompts
{
    private static bool _accountDeclined;
    private static OnlineService Online => App.Instance.Online;

    /// <summary>Offers the Discord sign-in when the internet needs it; <paramref name="status"/> tells how it goes.</summary>
    public static void OfferAccount(Control screen, Action rebuild, Action<string> status)
    {
        if (!Online.NeedsAccount || _accountDeclined || Online.IsActive || OS.GetEnvironment("ARCANUM_ONLINE_HOST").Length > 0
            || OS.GetEnvironment("ARCANUM_ONLINE_JOIN").Length > 0 || OS.GetEnvironment("ARCANUM_ONLINE_CODE").Length > 0) return;
        MenuKit.Modal(screen, "Play on the internet",
            "Sign in with Discord to host and join games on the internet. Your online identity follows your Discord account to any computer; " +
            "the game only learns your Discord user id and name. Games on the local network don't need it.", null,
            ("Local network only", () => _accountDeclined = true),
            ("Sign in with Discord", () => SignInWithDiscord(screen, rebuild, status)));
    }

    public static async void SignInWithDiscord(Control screen, Action rebuild, Action<string> status)
    {
        status(Account.HasBrowser ? "Waiting for Discord in your browser…" : "Waiting for the sign-in on your phone or computer…");
        Control? codeDialog = null;
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(Account.HasBrowser ? 5 : 10));
            var name = await Account.SignInWithDiscordAsync(cancel.Token, code => codeDialog = AccountPrompt.ShowCode(screen, code, cancel));
            if (GodotObject.IsInstanceValid(codeDialog)) codeDialog!.QueueFree();
            if (!GodotObject.IsInstanceValid(screen)) return;
            AccountPrompt.OfferName(screen, name, rebuild);
            status("Signed in with Discord.");
            Online.SignIn(Settings.PlayerName);
        }
        catch (OperationCanceledException)
        {
            if (GodotObject.IsInstanceValid(codeDialog)) codeDialog!.QueueFree();
            if (GodotObject.IsInstanceValid(screen)) status("Not signed in; you can sign in from the settings.");
        }
        catch (Exception e)
        {
            if (GodotObject.IsInstanceValid(codeDialog)) codeDialog!.QueueFree();
            if (GodotObject.IsInstanceValid(screen)) status(e is System.Net.Http.HttpRequestException ? "The sign-in service can't be reached; try again later." : e.Message);
        }
    }
}
