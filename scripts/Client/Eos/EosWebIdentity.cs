// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Arcanum.Client.Eos;

/// <summary>
/// The player's identity token from the online services' web interface, for systems the services' library doesn't run on
/// (a console): the sign-in provider's token (Discord's access token, Google's ID token) is exchanged for the same identity the library signs in to (the same player on
/// every device), which the career service accepts. Kept until shortly before it expires.
/// </summary>
internal static class EosWebIdentity
{
    private const string TokenUrl = "https://api.epicgames.dev/auth/v1/oauth/token";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly SemaphoreSlim Asking = new(1, 1);
    private static (string Token, DateTime Until, string Credential)? _kept;

    /// <summary>Whether this build has the services' keys.</summary>
    public static bool Available => EosKeys.Current is not null;

    /// <summary>A current identity token, or null when the player hasn't signed in (or the services refused).</summary>
    public static async Task<string?> IdTokenAsync(CancellationToken cancel = default)
    {
        if (EosKeys.Current is not { } keys) return null;
        await Asking.WaitAsync(cancel);
        try
        {
            if (await Account.CredentialAsync(cancel) is not { } credential) return null;
            // A kept token is the identity of the credential it was made with (the player may have switched accounts since).
            if (_kept is { } kept && kept.Credential == credential.Token && kept.Until > DateTime.UtcNow.AddMinutes(5)) return kept.Token;
            // The request is made and its answer read on a worker thread: setting up a connection takes long on slow devices.
            var answer = await Task.Run(() => AskAsync(keys, credential.Provider, credential.Token, cancel), cancel);
            if (answer.Identity is not { } identity)
            {
                Godot.GD.Print(answer.NoPlayer
                    ? Loc.T($"Online services: this {Account.NameOf(credential.Provider)} account has no player yet (made on a computer).")
                    : Loc.T($"Online services: the web sign-in was refused ({answer.Status})."));
                // A token the services no longer take: the next try asks the provider for a fresh one.
                if (answer.Status is 400 or 401 or 500) Account.ForgetAccessToken();
                return null;
            }
            _kept = (identity.Token, identity.Until, credential.Token);
            return identity.Token;
        }
        finally { Asking.Release(); }
    }

    /// <summary>
    /// The player an account reaches (its product user id), or null when the account has no player yet: the web interface
    /// signs in only to players that exist; making one or linking an account to one needs the services' library (a computer).
    /// </summary>
    public static async Task<string?> PlayerOfAsync(SignInProvider provider, string token, CancellationToken cancel = default)
    {
        var keys = EosKeys.Current ?? throw new InvalidOperationException(Loc.T("This build can't reach the online services."));
        var answer = await Task.Run(() => AskAsync(keys, provider, token, cancel), cancel);
        if (answer.NoPlayer) return null;
        return answer.Player ?? throw new InvalidOperationException(Loc.T($"The online services refused the sign-in ({answer.Status})."));
    }

    private sealed record Answer(int Status, (string Token, DateTime Until)? Identity, string? Player, bool NoPlayer);

    private static async Task<Answer> AskAsync(EosKeys keys, SignInProvider provider, string token, CancellationToken cancel)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "external_auth",
            ["external_auth_type"] = provider == SignInProvider.Google ? "google_id_token" : "discord_access_token",
            ["external_auth_token"] = token,
            ["deployment_id"] = keys.DeploymentId,
            ["nonce"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
        };
        // A Google ID token carries no display name, and the services refuse it without one (as the library's sign-in does).
        if (provider == SignInProvider.Google) form["display_name"] = DisplayName(Settings.PlayerName);
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{keys.ClientId}:{keys.ClientSecret}")));
        using var response = await Http.SendAsync(request, cancel);
        var body = await response.Content.ReadAsStringAsync(cancel);
        int status = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode) return new Answer(status, null, null, NoPlayer(body));
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        var player = root.TryGetProperty("product_user_id", out var user) ? user.GetString() : null;
        var identity = (root.TryGetProperty("id_token", out var id) ? id : root.GetProperty("access_token")).GetString();
        if (identity is not { Length: > 0 }) return new Answer(status, null, player, false);
        var until = root.TryGetProperty("expires_at", out var at) && at.GetString() is { } text && DateTime.TryParse(text, null,
            System.Globalization.DateTimeStyles.AdjustToUniversal, out var expires)
            ? expires
            : DateTime.UtcNow.AddSeconds(root.TryGetProperty("expires_in", out var seconds) ? seconds.GetInt32() : 3600);
        return new Answer(status, (identity, until), player, false);
    }

    /// <summary>The services' answer for an account no player has yet ("user not found", with a token to make one in the library).</summary>
    internal static bool NoPlayer(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("errorCode", out var code) && code.GetString() == "errors.com.epicgames.eos.auth.user_not_found";
        }
        catch (JsonException) { return false; }
    }

    /// <summary>The name the services take: at most 32 characters, never empty (as the library's sign-in).</summary>
    internal static string DisplayName(string name) => name.Length > 32 ? name[..32] : name.Length == 0 ? Loc.T("Player") : name;
}
