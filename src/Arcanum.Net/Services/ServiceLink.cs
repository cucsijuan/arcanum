// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Arcanum.Net.Services;

/// <summary>
/// A sign-in through the career service's link pages: the service makes a short code, the player signs in with the
/// provider on the link page (typing the code from a phone or computer, or on a page the game opens with the code filled
/// in), and the device asks the service every few seconds until the player has signed in there, or the code expires.
/// </summary>
public static class ServiceLink
{
    /// <param name="provider">The provider's name for the service ("google"), or empty for Discord.</param>
    /// <param name="shownName">The provider's name for the player, in errors.</param>
    /// <param name="show">Gets the code and the page to type it on, once the service has made it.</param>
    public static async Task<SignInTokens> SignInAsync(HttpClient service, string provider, string shownName, Action<SignInCode> show,
        CancellationToken cancel)
    {
        using var started = await service.PostAsync(provider.Length == 0 ? "auth/link" : $"auth/link?provider={Uri.EscapeDataString(provider)}", null, cancel);
        if (started.StatusCode == HttpStatusCode.ServiceUnavailable)
            throw new InvalidOperationException($"{shownName} sign-in isn't available yet.");
        started.EnsureSuccessStatusCode();
        var link = await started.Content.ReadFromJsonAsync<Start>(cancel)
            ?? throw new InvalidOperationException("The career service sent no code.");
        show(new SignInCode(link.Code, link.Url, TimeSpan.FromSeconds(link.ExpiresIn)));
        var interval = TimeSpan.FromSeconds(Math.Max(1, link.Interval));
        while (true)
        {
            await Task.Delay(interval, cancel);
            using var response = await service.PostAsJsonAsync("auth/link/poll", new { deviceToken = link.DeviceToken }, cancel);
            switch (response.StatusCode)
            {
                case HttpStatusCode.Accepted:
                    continue; // the player hasn't finished yet
                case HttpStatusCode.Unauthorized:
                    throw new SignInRefusedException($"{shownName} sign-in was cancelled.");
                case HttpStatusCode.NotFound:
                    throw new SignInRefusedException("The sign-in code expired; try again.");
            }
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<SignInTokens>(cancel)
                ?? throw new InvalidOperationException("The career service sent no tokens.");
        }
    }

    /// <summary>The page that sends the player straight to the provider for this code (the link page's "Continue").</summary>
    public static string GoUrl(SignInCode code) => $"{code.Url.TrimEnd('/')}/go?code={Uri.EscapeDataString(code.Code)}";

    private sealed record Start(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("deviceToken")] string DeviceToken,
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("expiresIn")] int ExpiresIn,
        [property: JsonPropertyName("interval")] int Interval);
}
