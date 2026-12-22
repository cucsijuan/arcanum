// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Net.Services;
using Godot;
using FileAccess = Godot.FileAccess;

namespace Arcanum.Client;

/// <summary>The sign-in providers a player can use (any of them, linked to one online identity).</summary>
public enum SignInProvider { Discord, Google }

/// <summary>
/// The player's account: the external sign-ins (Discord, Google) that the online services use instead of a device account,
/// so the player's identity follows them to other devices. Several providers can be linked to the same identity; the
/// device keeps a refresh token for each one the player signed in with here (user://account.json, readable only by this
/// user) and signs in to the online services with the current one. Access and ID tokens are asked for when needed.
/// </summary>
public static class Account
{
    /// <summary>The Discord application (public: its secret stays on the career service).</summary>
    public const string DiscordClientId = "1558829463402315846";

    /// <summary>The career service (ARCANUM_CAREER_SERVICE changes it, for a local test service).</summary>
    public static readonly Uri ServiceUrl = new(System.Environment.GetEnvironmentVariable("ARCANUM_CAREER_SERVICE") is { Length: > 0 } url
        ? url.TrimEnd('/') + "/" : "https://arcanum-career.duckdns.org/");

    /// <summary>Every provider, in the order the settings list them.</summary>
    public static readonly SignInProvider[] Providers = { SignInProvider.Discord, SignInProvider.Google };

    private const string Path = "user://account.json";
    private static readonly System.Net.Http.HttpClient Http = new() { BaseAddress = ServiceUrl, Timeout = TimeSpan.FromSeconds(20) };
    private static readonly DiscordSignIn Discord = new(Http, DiscordClientId);
    private static readonly GoogleSignIn Google = new(Http);
    private static readonly System.Net.Http.HttpClient DiscordApi = new() { BaseAddress = new Uri("https://discord.com/api/v10/"), Timeout = TimeSpan.FromSeconds(15) };
    private static readonly Dictionary<SignInProvider, string> RefreshTokens = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<SignInProvider, (string Token, DateTime Until)> Access = new();
    private static SignInProvider? _current;
    private static bool _loaded;
    private static readonly SemaphoreSlim Refreshing = new(1, 1);

    /// <summary>
    /// Testing two instances on one computer without two Discord accounts: ARCANUM_EOS_DEVICE=1 (or ARCANUM_EOS_NEW_DEVICE=1)
    /// signs in to the online services with a device account instead.
    /// </summary>
    public static bool UsesDeviceAccount =>
        System.Environment.GetEnvironmentVariable("ARCANUM_EOS_DEVICE") == "1" || System.Environment.GetEnvironmentVariable("ARCANUM_EOS_NEW_DEVICE") == "1";

    /// <summary>The account changed (signed in or out, a provider added or dropped).</summary>
    public static event Action? Changed;

    /// <summary>The player has signed in on this device, with any provider.</summary>
    public static bool SignedIn
    {
        get { Load(); lock (RefreshTokens) return RefreshTokens.Count > 0; }
    }

    /// <summary>The player has signed in with this provider on this device.</summary>
    public static bool Has(SignInProvider provider)
    {
        Load();
        lock (RefreshTokens) return RefreshTokens.ContainsKey(provider);
    }

    /// <summary>The provider the online services' sign-in uses (the one signed in with last), or null when signed out.</summary>
    public static SignInProvider? Current
    {
        get { Load(); return _current; }
    }

    public static string NameOf(SignInProvider provider) => provider switch
    {
        SignInProvider.Google => Loc.T("Google"),
        _ => Loc.T("Discord"),
    };

    /// <summary>Whether the game can open pages in a browser here (desktop systems); elsewhere it signs in with a code.</summary>
    /// <remarks>ARCANUM_SIGNIN_CODE=1 (testing): signs in with a code, as a device without a browser does.</remarks>
    public static bool HasBrowser => OS.GetEnvironment("ARCANUM_SIGNIN_CODE") != "1" && OS.GetName() is "Windows" or "macOS" or "Linux" or "FreeBSD" or "NetBSD" or "OpenBSD" or "BSD";

    /// <summary>
    /// Signs in with <paramref name="provider"/>: opens its page in the browser (or, without one, has
    /// <paramref name="showCode"/> show a code to sign in with on a phone or computer) and waits for the player (until
    /// <paramref name="cancel"/>). Returns the tokens without keeping them: <see cref="Keep"/> keeps them once the
    /// sign-in is accepted (a link may still be refused).
    /// </summary>
    public static Task<SignInTokens> AskAsync(SignInProvider provider, CancellationToken cancel, Action<SignInCode>? showCode = null)
    {
        bool browser = showCode is null || HasBrowser;
        return provider switch
        {
            SignInProvider.Google => Google.SignInAsync(browser ? url => OS.ShellOpen(url) : null, showCode, cancel),
            _ => browser ? Discord.SignInAsync(url => OS.ShellOpen(url), cancel) : Discord.LinkAsync(showCode!, cancel),
        };
    }

    /// <summary>Signs in with <paramref name="provider"/> and keeps it as the current sign-in; returns the player's name there (null when unknown).</summary>
    public static async Task<string?> SignInAsync(SignInProvider provider, CancellationToken cancel, Action<SignInCode>? showCode = null)
    {
        var tokens = await AskAsync(provider, cancel, showCode);
        Keep(provider, tokens, current: true);
        return await NameAsync(provider, tokens, cancel);
    }

    /// <summary>The player's name at the provider, offered as their player name (null when the provider doesn't say).</summary>
    public static async Task<string?> NameAsync(SignInProvider provider, SignInTokens tokens, CancellationToken cancel)
    {
        if (provider == SignInProvider.Google) return GoogleSignIn.NameOf(tokens.IdToken);
        try { return await DiscordSignIn.NameAsync(DiscordApi, tokens.AccessToken, cancel); }
        catch (Exception) { return null; } // the name is only offered
    }

    /// <summary>The token the online services take for a provider's tokens (Discord: the access token; Google: the ID token).</summary>
    public static string CredentialOf(SignInProvider provider, SignInTokens tokens) =>
        provider == SignInProvider.Google ? tokens.IdToken ?? "" : tokens.AccessToken;

    /// <summary>
    /// The credential for the online services' sign-in: the current provider's token, or another provider's when the
    /// current one no longer works (that one is then dropped from this device). Null when the player isn't signed in.
    /// </summary>
    public static async Task<(SignInProvider Provider, string Token)?> CredentialAsync(CancellationToken cancel = default)
    {
        Load();
        while (true)
        {
            SignInProvider[] order;
            lock (RefreshTokens)
                order = RefreshTokens.Keys.OrderBy(p => p == _current ? 0 : 1).ThenBy(p => Array.IndexOf(Providers, p)).ToArray();
            if (order.Length == 0) return null;
            if (await TokenAsync(order[0], cancel) is { } token) return (order[0], token);
            // TokenAsync dropped that provider (refused): try the next one.
        }
    }

    /// <summary>A current token of this provider for the online services, or null when the player hasn't signed in with it here (or it was refused: then it is dropped).</summary>
    public static async Task<string?> TokenAsync(SignInProvider provider, CancellationToken cancel = default)
    {
        Load();
        await Refreshing.WaitAsync(cancel);
        try
        {
            if (Access.TryGetValue(provider, out var access) && access.Until > DateTime.UtcNow.AddMinutes(5)) return access.Token;
            string? refresh;
            lock (RefreshTokens) RefreshTokens.TryGetValue(provider, out refresh);
            if (refresh is null) return null;
            try
            {
                // The request and the file are slow on some devices.
                await Task.Run(async () =>
                {
                    var tokens = provider == SignInProvider.Google ? await Google.RefreshAsync(refresh, cancel) : await Discord.RefreshAsync(refresh, cancel);
                    Keep(provider, tokens, current: false, announce: false);
                }, cancel);
                return Access.TryGetValue(provider, out var fresh) ? fresh.Token : null;
            }
            catch (SignInRefusedException)
            {
                Forget(provider);
                return null;
            }
        }
        finally { Refreshing.Release(); }
    }

    /// <summary>Forgets the access tokens kept, so the next ones are fresh (asked for with the refresh tokens).</summary>
    public static void ForgetAccessToken() => Access.Clear();

    /// <summary>Signs out of every provider on this device.</summary>
    public static void SignOut()
    {
        lock (RefreshTokens) RefreshTokens.Clear();
        Access.Clear();
        _current = null;
        Save();
        MeshRelay.ForgetKey(); // it belongs to the account signed out
        Changed?.Invoke();
    }

    /// <summary>Drops one provider's sign-in from this device; the current sign-in moves to another one if there is one.</summary>
    public static void Forget(SignInProvider provider)
    {
        Load();
        bool last;
        lock (RefreshTokens)
        {
            RefreshTokens.Remove(provider);
            last = RefreshTokens.Count == 0;
            if (_current == provider) _current = last ? null : RefreshTokens.Keys.OrderBy(p => Array.IndexOf(Providers, p)).First();
        }
        Access.TryRemove(provider, out _);
        if (last) MeshRelay.ForgetKey();
        Save();
        Changed?.Invoke();
    }

    /// <summary>Keeps a provider's tokens on this device (<paramref name="current"/>: the online services sign in with it from now on).</summary>
    public static void Keep(SignInProvider provider, SignInTokens tokens, bool current, bool announce = true)
    {
        Load();
        var credential = CredentialOf(provider, tokens);
        if (credential.Length > 0) Access[provider] = (credential, DateTime.UtcNow.AddSeconds(Math.Max(60, tokens.ExpiresIn)));
        lock (RefreshTokens)
        {
            if (tokens.RefreshToken.Length > 0) RefreshTokens[provider] = tokens.RefreshToken;
            if (current || _current is null) _current = provider;
        }
        Save();
        if (announce) Changed?.Invoke();
    }

    private static string FileKey(SignInProvider provider) => provider == SignInProvider.Google ? "googleRefreshToken" : "discordRefreshToken";

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        if (!FileAccess.FileExists(Path)) return;
        try
        {
            using var json = JsonDocument.Parse(FileAccess.GetFileAsString(Path));
            lock (RefreshTokens)
                foreach (var provider in Providers)
                    if (json.RootElement.TryGetProperty(FileKey(provider), out var token) && token.GetString() is { Length: > 0 } value)
                        RefreshTokens[provider] = value;
            _current = json.RootElement.TryGetProperty("current", out var current) && Enum.TryParse<SignInProvider>(current.GetString(), true, out var named)
                && RefreshTokens.ContainsKey(named) ? named : RefreshTokens.Keys.OrderBy(p => Array.IndexOf(Providers, p)).FirstOrDefault();
            if (RefreshTokens.Count == 0) _current = null;
        }
        catch (JsonException e) { GD.PushWarning($"Account file unreadable: {e.Message}"); }
    }

    private static readonly object Saving = new();

    private static void Save()
    {
        lock (Saving) Write(ProjectSettings.GlobalizePath(Path));
    }

    private static void Write(string file)
    {
        Dictionary<string, string> data;
        lock (RefreshTokens)
        {
            data = RefreshTokens.ToDictionary(t => FileKey(t.Key), t => t.Value);
            if (_current is { } current && data.Count > 1) data["current"] = current.ToString().ToLowerInvariant();
        }
        if (data.Count == 0)
        {
            if (File.Exists(file)) File.Delete(file);
            return;
        }
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = System.IO.FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var stream = new FileStream(file, options);
        JsonSerializer.Serialize(stream, data);
    }
}
