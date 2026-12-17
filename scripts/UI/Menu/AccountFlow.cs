// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Net.Services;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// The sign-in steps the settings and the online screens share: signing in with a provider (a first sign-in on a device
/// asks whether it is a new player or one the player already has with another provider), linking another provider to
/// the player, unlinking one, and switching to the player another account already has (players are never merged).
/// Each returns the line to show the player about how it went.
/// </summary>
public static class AccountFlow
{
    private static OnlineService Online => App.Instance.Online;

    /// <summary>How long a sign-in waits for the player: the browser, or a code typed on another device.</summary>
    public static TimeSpan Patience => TimeSpan.FromMinutes(Account.HasBrowser ? 5 : 10);

    /// <summary>Signs in with <paramref name="provider"/>; when already signed in, links it instead.</summary>
    /// <param name="nameUsed">After the provider's name became the player's.</param>
    public static async Task<string> SignInAsync(Control screen, SignInProvider provider, CancellationTokenSource cancel, Action? nameUsed = null)
    {
        if (Account.SignedIn) return await LinkAsync(screen, provider, cancel);
        var tokens = await AskAsync(screen, provider, cancel);
        var links = Online.Links;
        if (links is not null && Account.Providers.FirstOrDefault(p => p != provider) is var other
            && !await links.HasPlayerAsync(provider, Account.CredentialOf(provider, tokens)))
        {
            bool existing = await ChooseAsync(screen, "A new player?",
                $"This {Account.NameOf(provider)} account has no Arcanum player yet. Start a new player with it, or add it to the " +
                $"player you already have with {Account.NameOf(other)} (you sign in with {Account.NameOf(other)} first; both then reach the same player).",
                ("New player", false), ($"Sign in with {Account.NameOf(other)}", true));
            if (existing)
            {
                var first = await AskAsync(screen, other, cancel);
                Account.Keep(other, first, current: true);
                await links.LinkedAsync(Settings.PlayerName, cancel.Token); // signs in as that player
                var outcome = await links.LinkAsync(provider, Account.CredentialOf(provider, tokens));
                if (outcome != LinkOutcome.OtherProfile) Account.Keep(provider, tokens, current: false);
                AccountPrompt.OfferName(screen, await Account.NameAsync(other, first, cancel.Token), other, nameUsed);
                return $"Signed in with {Account.NameOf(other)}; your {Account.NameOf(provider)} account is linked to the same player.";
            }
        }
        Account.Keep(provider, tokens, current: true);
        AccountPrompt.OfferName(screen, await Account.NameAsync(provider, tokens, cancel.Token), provider, nameUsed);
        return $"Signed in with {Account.NameOf(provider)}.";
    }

    /// <summary>Links <paramref name="provider"/> to the signed-in player (the player signs in with it to prove it's theirs).</summary>
    public static async Task<string> LinkAsync(Control screen, SignInProvider provider, CancellationTokenSource cancel)
    {
        var links = Online.Links ?? throw new InvalidOperationException("Linking accounts needs the game on a computer.");
        var tokens = await AskAsync(screen, provider, cancel);
        var linked = await links.LinkedAsync(Settings.PlayerName, cancel.Token);
        switch (await links.LinkAsync(provider, Account.CredentialOf(provider, tokens)))
        {
            case LinkOutcome.Linked:
                Account.Keep(provider, tokens, current: false);
                return $"Linked: signing in with {Account.NameOf(provider)} now reaches this player too.";
            case LinkOutcome.AlreadyLinked:
                Account.Keep(provider, tokens, current: false);
                return $"That {Account.NameOf(provider)} account was already linked to this player.";
        }
        string others = string.Join(" and ", linked.Select(Account.NameOf));
        bool switchPlayer = await ChooseAsync(screen, "Another player",
            $"This {Account.NameOf(provider)} account already has its own Arcanum player, so it can't be linked to this one " +
            $"(players are never merged). You can play as that player on this device instead: this one stays yours, with {others}.",
            ("Stay with this player", false), ("Play as that player", true));
        if (!switchPlayer) return $"Not linked: that {Account.NameOf(provider)} account has its own player.";
        Account.SignOut();
        Account.Keep(provider, tokens, current: true);
        MenuKit.Modal(screen, "Restart the game",
            "You're signed in as the other player. Restart the game to play as that player online.", null,
            ("Later", () => { }), ("Restart now", () =>
            {
                OS.SetRestartOnExit(true);
                screen.GetTree().Quit();
            }));
        return $"Signed in as the player of that {Account.NameOf(provider)} account; restart the game to play as them.";
    }

    /// <summary>Unlinks <paramref name="provider"/> from the player (never the last account linked).</summary>
    public static async Task<string> UnlinkAsync(Control screen, SignInProvider provider, IReadOnlyList<SignInProvider> linked, CancellationTokenSource cancel)
    {
        if (linked.Count(p => p != provider) == 0)
            return $"{Account.NameOf(provider)} is your only sign-in: link another account before unlinking this one.";
        var links = Online.Links ?? throw new InvalidOperationException("Linking accounts needs the game on a computer.");
        if (!await ChooseAsync(screen, $"Unlink {Account.NameOf(provider)}?",
                $"Signing in with this {Account.NameOf(provider)} account will no longer reach this player. You can link it again later.",
                ("Keep it", false), ("Unlink", true)))
            return "";
        // The player stays signed in with another linked account: one must be on this device.
        if (!linked.Any(p => p != provider && Account.Has(p)))
        {
            var stay = linked.First(p => p != provider);
            Account.Keep(stay, await AskAsync(screen, stay, cancel), current: false);
        }
        // The online services only unlink an account that has just signed in.
        var token = await Account.TokenAsync(provider, cancel.Token)
                    ?? Account.CredentialOf(provider, await AskAsync(screen, provider, cancel));
        await links.UnlinkAsync(provider, token, () => Account.Forget(provider));
        return $"Unlinked: signing in with {Account.NameOf(provider)} no longer reaches this player.";
    }

    /// <summary>The provider's tokens: its page in the browser, or the code to type on another device.</summary>
    private static async Task<SignInTokens> AskAsync(Control screen, SignInProvider provider, CancellationTokenSource cancel)
    {
        Control? dialog = null;
        try { return await Account.AskAsync(provider, cancel.Token, code => dialog = AccountPrompt.ShowCode(screen, code, cancel, provider)); }
        finally
        {
            if (GodotObject.IsInstanceValid(dialog)) dialog!.QueueFree();
        }
    }

    private static Task<bool> ChooseAsync(Control screen, string title, string text, (string Text, bool Value) no, (string Text, bool Value) yes)
    {
        var chosen = new TaskCompletionSource<bool>();
        MenuKit.Modal(screen, title, text, null, (no.Text, () => chosen.TrySetResult(no.Value)), (yes.Text, () => chosen.TrySetResult(yes.Value)));
        return chosen.Task;
    }

    /// <summary>What a failed step says to the player.</summary>
    public static string Failure(Exception e) => e is System.Net.Http.HttpRequestException ? "The sign-in service can't be reached; try again later." : e.Message;
}
