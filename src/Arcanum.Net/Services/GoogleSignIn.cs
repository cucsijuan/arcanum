// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Arcanum.Net.Services;

/// <summary>
/// Signing in with Google, always through the career service's link pages (the service holds the client secret and
/// Google's only redirect): where the game can open a browser it opens the page with the code filled in, elsewhere it
/// shows the code. Only the basic sign-in scopes are asked for (no email); the ID token signs in to the online services.
/// </summary>
public sealed class GoogleSignIn(HttpClient service)
{
    /// <param name="openBrowser">Opens a page, where the game can; null shows the code instead.</param>
    /// <param name="showCode">Shows the code and the page to type it on, where there is no browser.</param>
    public Task<SignInTokens> SignInAsync(Action<string>? openBrowser, Action<SignInCode>? showCode, CancellationToken cancel) =>
        ServiceLink.SignInAsync(service, "google", "Google", code =>
        {
            if (openBrowser is not null) openBrowser(ServiceLink.GoUrl(code));
            else showCode?.Invoke(code);
        }, cancel);

    /// <summary>A new ID token from a refresh token, without the player (Google keeps the same refresh token).</summary>
    public async Task<SignInTokens> RefreshAsync(string refreshToken, CancellationToken cancel)
    {
        using var response = await service.PostAsJsonAsync("auth/google/refresh", new { refreshToken }, cancel);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new SignInRefusedException("Google sign-in expired; sign in again.");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<SignInTokens>(cancel)
            ?? throw new InvalidOperationException("The career service sent no tokens.");
    }

    /// <summary>The player's name in a Google ID token ("name", or "given_name"), or null. Read only to offer it as the player's name.</summary>
    public static string? NameOf(string? idToken)
    {
        var parts = idToken?.Split('.');
        if (parts is not { Length: 3 }) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            foreach (var field in new[] { "name", "given_name" })
                if (json.RootElement.TryGetProperty(field, out var value) && value.GetString() is { Length: > 0 } name) return name.Trim();
        }
        catch (Exception e) when (e is FormatException or JsonException) { }
        return null;
    }
}
