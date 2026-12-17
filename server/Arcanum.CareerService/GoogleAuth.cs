// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Arcanum.CareerService;

/// <summary>The Google OAuth client (a web client). The secret comes from the environment (Google__ClientSecret), never from the repository.</summary>
public sealed class GoogleOptions
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string AuthorizeUrl { get; set; } = "https://accounts.google.com/o/oauth2/v2/auth";
    public string TokenUrl { get; set; } = "https://oauth2.googleapis.com/token";

    /// <summary>Where Google sends the answer of a sign-in (registered as a redirect of the OAuth client).</summary>
    public string LinkRedirectUri { get; set; } = "";
}

public sealed record GoogleRefreshRequest(string RefreshToken);

/// <summary>
/// Exchanges Google authorization codes and refresh tokens with the client's secret. Only the basic sign-in scopes are
/// asked for ("openid profile": no email); the ID token is what the online services take.
/// </summary>
public sealed class GoogleAuth(HttpClient http, IOptions<GoogleOptions> options, ILogger<GoogleAuth> log)
{
    public bool Configured => options.Value.ClientId.Length > 0 && options.Value.ClientSecret.Length > 0;

    /// <summary>Google's authorization page for a sign-in with this state and PKCE challenge.</summary>
    public string AuthorizeUrl(string state, string challenge)
    {
        var app = options.Value;
        // "consent" so Google sends a refresh token every time; "select_account" so a player with several accounts picks one.
        return $"{app.AuthorizeUrl}?response_type=code&client_id={Uri.EscapeDataString(app.ClientId)}"
            + $"&scope={Uri.EscapeDataString("openid profile")}&redirect_uri={Uri.EscapeDataString(app.LinkRedirectUri)}"
            + $"&state={Uri.EscapeDataString(state)}&code_challenge={challenge}&code_challenge_method=S256"
            + $"&access_type=offline&prompt={Uri.EscapeDataString("select_account consent")}";
    }

    /// <summary>The tokens for an authorization code Google sent to the link callback, or null when Google refuses.</summary>
    public Task<SignInTokens?> Exchange(string code, string verifier, CancellationToken cancel) =>
        Tokens(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = options.Value.LinkRedirectUri,
        }, cancel);

    public async Task<IResult> Refresh(GoogleRefreshRequest request, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken)) return Results.BadRequest(new { error = "invalid_request" });
        if (!Configured)
        {
            log.LogError("The Google client isn't configured (Google__ClientId / Google__ClientSecret).");
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        // Google's refresh answer has no new refresh token: the game keeps the one it has.
        return await Tokens(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = request.RefreshToken,
            }, cancel) is { } tokens
            ? Results.Ok(tokens)
            : Results.Json(new { error = "google_refused" }, statusCode: StatusCodes.Status401Unauthorized);
    }

    private async Task<SignInTokens?> Tokens(Dictionary<string, string> form, CancellationToken cancel)
    {
        var app = options.Value;
        if (!Configured)
        {
            log.LogError("The Google client isn't configured (Google__ClientId / Google__ClientSecret).");
            return null;
        }
        form["client_id"] = app.ClientId;
        form["client_secret"] = app.ClientSecret;
        using var response = await http.PostAsync(app.TokenUrl, new FormUrlEncodedContent(form), cancel);
        var body = await response.Content.ReadAsStringAsync(cancel);
        if (!response.IsSuccessStatusCode)
        {
            log.LogInformation("Google refused a {Grant}: {Status}", form["grant_type"], (int)response.StatusCode);
            return null;
        }
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        if (!root.TryGetProperty("id_token", out var id) || id.GetString() is not { Length: > 0 } idToken)
        {
            log.LogWarning("Google answered a {Grant} without an ID token.", form["grant_type"]);
            return null;
        }
        return new SignInTokens(
            root.GetProperty("access_token").GetString() ?? "",
            root.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() ?? "" : "",
            root.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 0,
            idToken);
    }
}
