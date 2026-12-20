// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Arcanum.CareerService;

/// <summary>What a device without a browser gets to start a sign-in: the code to show, and its own secret to ask with.</summary>
public sealed record LinkStart(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("deviceToken")] string DeviceToken,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("expiresIn")] int ExpiresIn,
    [property: JsonPropertyName("interval")] int Interval);

public sealed record LinkPoll(string DeviceToken);

/// <summary>The sign-in providers a link can use.</summary>
public enum SignInProvider { Discord, Google }

/// <summary>
/// Signing in through this service's pages. A device that can't show the provider's pages (a console, a television) asks
/// for a link and shows its short code; the player opens the link page on a phone or computer, types the code and signs
/// in there. A device with a browser (Google sign-in on a computer) opens the same page with the code filled in. The
/// provider sends its answer to this service, which exchanges it with the client secret and keeps the tokens until the
/// device, asking with its own secret, takes them (once). Links last ten minutes and live only in memory.
/// </summary>
public sealed class SignInLinks(DiscordAuth discord, GoogleAuth google, IOptions<DiscordOptions> options, TimeProvider clock,
    ServiceMetrics? metrics = null)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    public const int PollSeconds = 3;

    // No 0/O, 1/I/L: the code is read off a screen and typed by hand.
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private sealed class Link
    {
        public required string Code, DeviceToken, State, Verifier;
        public required SignInProvider Provider;
        public required DateTimeOffset Expires;
        public SignInTokens? Tokens;
        public bool Refused;
    }

    private readonly ConcurrentDictionary<string, Link> _byCode = new();

    /// <summary>How many sign-ins are waiting for their code now (for the operator's dashboard).</summary>
    public int Waiting
    {
        get
        {
            Prune();
            return _byCode.Count;
        }
    }

    public LinkStart Start(SignInProvider provider = SignInProvider.Discord)
    {
        Prune();
        string code;
        do code = NewCode(); while (_byCode.ContainsKey(code));
        var link = new Link
        {
            Code = code, Provider = provider, DeviceToken = Secret(32), State = Secret(16), Verifier = Secret(48),
            Expires = clock.GetUtcNow() + Lifetime,
        };
        _byCode[code] = link;
        return new LinkStart(Shown(code), link.DeviceToken, options.Value.LinkPage, (int)Lifetime.TotalSeconds, PollSeconds);
    }

    /// <summary>The device's question: 202 while waiting, the tokens once, 401 when Discord refused, 404 when gone.</summary>
    public IResult Poll(LinkPoll request)
    {
        Prune();
        var link = _byCode.Values.FirstOrDefault(l => FixedEquals(l.DeviceToken, request.DeviceToken ?? ""));
        if (link is null) return Results.NotFound(new { error = "expired" });
        if (link.Refused)
        {
            _byCode.TryRemove(link.Code, out _);
            return Results.Json(new { error = link.Provider == SignInProvider.Google ? "google_refused" : "discord_refused" },
                statusCode: StatusCodes.Status401Unauthorized);
        }
        if (link.Tokens is not { } tokens) return Results.Json(new { status = "pending" }, statusCode: StatusCodes.Status202Accepted);
        _byCode.TryRemove(link.Code, out _);
        return Results.Ok(tokens);
    }

    /// <summary>The provider's authorization page for the link with this code, or null when there is none.</summary>
    public string? AuthorizeUrl(string? typed)
    {
        Prune();
        if (Normalize(typed) is not { } code || !_byCode.TryGetValue(code, out var link) || link.Tokens is not null) return null;
        if (link.Provider == SignInProvider.Google) return google.AuthorizeUrl(link.State, Challenge(link.Verifier));
        var app = options.Value;
        return "https://discord.com/oauth2/authorize?response_type=code"
            + $"&client_id={Uri.EscapeDataString(app.ClientId)}&scope=identify"
            + $"&redirect_uri={Uri.EscapeDataString(app.LinkRedirectUri)}&state={Uri.EscapeDataString(link.State)}";
    }

    /// <summary>The provider's answer: exchanges the code and keeps the tokens for the device. False when no link of that provider waits for it.</summary>
    public async Task<bool> Complete(SignInProvider provider, string? state, string? code, string? error, CancellationToken cancel)
    {
        Prune();
        var link = _byCode.Values.FirstOrDefault(l => l.Provider == provider && state is not null && FixedEquals(l.State, state));
        if (link is null || link.Tokens is not null) return false;
        if (string.IsNullOrEmpty(code) || error is not null)
        {
            link.Refused = true;
            return true;
        }
        var tokens = provider == SignInProvider.Google
            ? await google.Exchange(code, link.Verifier, cancel)
            : await discord.Tokens(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = options.Value.LinkRedirectUri,
            }, cancel);
        if (tokens is null) link.Refused = true;
        else
        {
            link.Tokens = tokens;
            metrics?.Count(provider == SignInProvider.Google ? "signin.google" : "signin.discord");
        }
        return true;
    }

    /// <summary>The code as typed (any case, with or without the dash or spaces), or null when it can't be one.</summary>
    public static string? Normalize(string? typed)
    {
        var code = new string((typed ?? "").ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        return code.Length == 8 && code.All(Alphabet.Contains) ? code : null;
    }

    /// <summary>How the code is shown: two groups of four.</summary>
    public static string Shown(string code) => $"{code[..4]}-{code[4..]}";

    private void Prune()
    {
        var now = clock.GetUtcNow();
        foreach (var (code, link) in _byCode)
            if (link.Expires <= now) _byCode.TryRemove(code, out _);
    }

    private static string NewCode() => new(Enumerable.Range(0, 8).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());

    private static string Secret(int bytes) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Challenge(string verifier) =>
        Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));

    /// <summary>The link page: the code box, or a message (after Discord's answer, or for a code that isn't waiting).</summary>
    public static string Page(string? message = null, string? code = null, bool error = false)
    {
        // Says plainly whose page this is and what it is for: a page that asks for a code and then sends the visitor to
        // a sign-in elsewhere must never pass for anyone else's.
        string body = message is null
            ? $"""
               <p>Signing in to <a href="/">Arcanum</a>, the free tabletop card game, from your phone or another computer.</p>
               <p>Type the code the game shows on your screen. If you didn't just start a sign-in in Arcanum yourself, close this page.</p>
               <form action="link/go" method="get">
                 <input name="code" value="{WebUtility.HtmlEncode(code ?? "")}" placeholder="ABCD-2345" maxlength="9" autocomplete="off" autocapitalize="characters" spellcheck="false" autofocus aria-label="Code from the game">
                 <button>Continue</button>
               </form>
               <p class="small">Then you sign in on Discord's or Google's own page, as you chose in the game. Arcanum never sees your password.</p>
               """
            : $"<p class=\"{(error ? "error" : "done")}\">{WebUtility.HtmlEncode(message)}</p>";
        return $$"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="robots" content="noindex"><base href="/"><title>Arcanum sign-in</title>
            <style>
              :root { color-scheme: dark; }
              body { margin: 0; min-height: 100vh; display: grid; place-items: center; background: #0d0b14; color: #ece8f4; font: 18px/1.5 system-ui, sans-serif; }
              main { width: min(440px, calc(100vw - 32px)); text-align: center; }
              h1 { font-size: 28px; letter-spacing: .08em; margin: 0 0 16px; color: #e9c46a; }
              a { color: #b9a6ff; }
              input { box-sizing: border-box; width: 100%; padding: 14px; font: 600 28px/1 ui-monospace, monospace; letter-spacing: .15em; text-align: center; text-transform: uppercase;
                      background: #1b1726; color: inherit; border: 1px solid #5b4a86; border-radius: 10px; }
              button { margin-top: 14px; width: 100%; padding: 14px; font: 600 18px system-ui, sans-serif; color: #1b1300; background: #e9c46a; border: 0; border-radius: 10px; }
              .small { font-size: 15px; color: #b5aec4; }
              .error { color: #ff9b8f; } .done { color: #9fe0a8; }
              footer { margin-top: 32px; font-size: 14px; color: #8f88a0; }
            </style></head>
            <body><main><h1>ARCANUM</h1>{{body}}
            <footer><a href="/">Arcanum</a> · <a href="/privacy">Privacy policy</a></footer></main></body></html>
            """;
    }
}
