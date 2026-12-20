// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Arcanum.CareerService;

/// <summary>The operator's access to the dashboard: a secret from the service's configuration (<c>Admin__Token</c>).</summary>
public sealed class AdminOptions
{
    /// <summary>The admin secret. Empty (or shorter than <see cref="AdminAccess.MinimumLength"/>): the admin pages don't exist (404).</summary>
    public string Token { get; set; } = "";
}

/// <summary>
/// The admin token when the configuration gives none: kept in a file only the service's user can read (in the service's
/// state folder on the server), made with a random value the first time. The operator reads it there; it is never logged.
/// </summary>
public static class AdminTokenFile
{
    public const string FileName = "admin-token";

    /// <summary>The token in <paramref name="folder"/>'s file, written first when there is none (32 random bytes, base64url).</summary>
    public static string LoadOrCreate(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (File.Exists(path) && File.ReadAllText(path).Trim() is { Length: >= AdminAccess.MinimumLength } kept) return kept;
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Directory.CreateDirectory(folder);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(path, options))
        using (var writer = new StreamWriter(stream)) writer.WriteLine(token);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return token;
    }
}

/// <summary>
/// Who may see the dashboard: a request with <c>Authorization: Bearer &lt;token&gt;</c>, or with the HTTP-only cookie the
/// login form sets (a value derived from the token, never the token itself). Compared in constant time.
/// </summary>
public sealed class AdminAccess(IOptions<AdminOptions> options)
{
    public const int MinimumLength = 16;
    public const string CookieName = "arcanum_admin";

    private string Token => options.Value.Token ?? "";

    public bool Enabled => Token.Length >= MinimumLength;

    public bool Allows(HttpRequest request)
    {
        if (!Enabled) return false;
        var header = request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.Ordinal) && Same(header[7..].Trim(), Token)) return true;
        return request.Cookies.TryGetValue(CookieName, out var cookie) && Same(cookie, CookieValue());
    }

    public bool IsToken(string? typed) => Enabled && Same(typed ?? "", Token);

    /// <summary>The cookie's value: a keyed hash of the token, so the cookie never carries the secret itself.</summary>
    public string CookieValue() =>
        Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Token), "arcanum-admin-cookie"u8)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Equal in constant time (both sides hashed first, so their lengths don't show).</summary>
    private static bool Same(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
}

public static class AdminEndpoints
{
    /// <summary>
    /// <c>GET /admin/metrics</c> (the dashboard, or the login form), <c>GET /admin/metrics.json</c> (the same data),
    /// <c>POST /admin/login</c> and <c>POST /admin/logout</c>. All 404 when no admin token is set.
    /// </summary>
    public static void MapAdmin(this IEndpointRouteBuilder app, Func<HttpContext, MetricsLive> live, string? loginLimit = null)
    {
        app.MapGet("/admin/metrics", (HttpContext http, AdminAccess access, ServiceMetrics metrics, int? days) =>
        {
            if (!access.Enabled) return Results.NotFound();
            Private(http);
            if (!access.Allows(http.Request)) return Html(AdminPages.Login(), StatusCodes.Status401Unauthorized);
            return Html(AdminPages.Dashboard(MetricsReport.Build(metrics, Window(days), live(http))));
        });
        app.MapGet("/admin/metrics.json", (HttpContext http, AdminAccess access, ServiceMetrics metrics, int? days) =>
        {
            if (!access.Enabled) return Results.NotFound();
            Private(http);
            if (!access.Allows(http.Request)) return Results.Unauthorized();
            return Results.Ok(MetricsReport.Build(metrics, Window(days), live(http)));
        });
        var login = app.MapPost("/admin/login", async (HttpContext http, AdminAccess access) =>
        {
            if (!access.Enabled) return Results.NotFound();
            Private(http);
            var form = http.Request.HasFormContentType ? await http.Request.ReadFormAsync(http.RequestAborted) : null;
            if (!access.IsToken(form?["token"].FirstOrDefault()))
                return Html(AdminPages.Login("That isn't the admin token."), StatusCodes.Status401Unauthorized);
            http.Response.Cookies.Append(AdminAccess.CookieName, access.CookieValue(), new CookieOptions
            {
                HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/admin", MaxAge = TimeSpan.FromDays(7),
            });
            return Results.Redirect("/admin/metrics", preserveMethod: false);
        });
        if (loginLimit is not null) login.RequireRateLimiting(loginLimit);
        app.MapPost("/admin/logout", (HttpContext http, AdminAccess access) =>
        {
            if (!access.Enabled) return Results.NotFound();
            Private(http);
            http.Response.Cookies.Delete(AdminAccess.CookieName, new CookieOptions { Path = "/admin", Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict });
            return Results.Redirect("/admin/metrics");
        });
    }

    private static int Window(int? days) => days is { } d && MetricsReport.Windows.Contains(d) ? d : 30;

    /// <summary>Never indexed, cached or framed; the page runs no script and loads nothing from elsewhere.</summary>
    private static void Private(HttpContext http)
    {
        var headers = http.Response.Headers;
        headers["X-Robots-Tag"] = "noindex, nofollow";
        headers.CacheControl = "no-store";
        headers["Referrer-Policy"] = "no-referrer";
        headers["X-Content-Type-Options"] = "nosniff";
        headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data:; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
    }

    private static IResult Html(string page, int status = StatusCodes.Status200OK) =>
        Results.Content(page, "text/html; charset=utf-8", statusCode: status);
}

/// <summary>The dashboard's pages, in the site's look (<see cref="SitePages"/>) and the design system's colors. Charts are inline SVG.</summary>
public static class AdminPages
{
    // The design system's tokens (docs/design-system/tokens.css).
    private const string Gold = "#f5d98f", Text = "#ece6f5", Dim = "#b3a8c7", Ok = "#8fe8ad", Bad = "#ffab90", Violet = "#b9a6ff", LineSoft = "rgba(226,176,74,.35)";
    private static readonly string[] LineColors = [Gold, Ok, Violet, Bad];

    public static string Login(string? error = null) => Shell("Arcanum service metrics", $"""
        <h1>SERVICE METRICS</h1>
        <p class="dim">For the operator of this service. Enter the admin token from the service's settings.</p>
        {(error is null ? "" : $"<p class=\"error\">{WebUtility.HtmlEncode(error)}</p>")}
        <form class="login" action="/admin/login" method="post">
          <input type="password" name="token" autocomplete="current-password" aria-label="Admin token" placeholder="Admin token" required autofocus>
          <button>Sign in</button>
        </form>
        """);

    public static string Dashboard(MetricsReport report)
    {
        var html = new StringBuilder();
        int days = report.Days.Count;
        html.Append("<header><h1>SERVICE METRICS</h1><form action=\"/admin/logout\" method=\"post\"><button class=\"link\">Sign out</button></form></header>\n");
        html.Append("<p class=\"dim\">")
            .Append(Enc($"{report.Days[0]} to {report.Days[^1]} (UTC) · updated {report.Generated.UtcDateTime:yyyy-MM-dd HH:mm} · counting since {report.CountingSince} · up {Duration(report.Live.UptimeSeconds)}"))
            .Append("</p>\n<nav>");
        foreach (var w in MetricsReport.Windows)
            html.Append(w == days ? $"<span class=\"on\">{w} days</span>" : $"<a href=\"/admin/metrics?days={w}\">{w} days</a>");
        html.Append(" · <a href=\"/admin/metrics.json?days=").Append(days).Append("\">JSON</a></nav>\n");

        html.Append("<section class=\"tiles\">\n");
        foreach (var f in report.Summary)
            html.Append("<div class=\"tile\"><div class=\"value\">").Append(Enc(Format(f.Value, f.Unit))).Append("</div><div class=\"label\">")
                .Append(Enc(f.Label)).Append("</div>")
                .Append(f.Note.Length > 0 ? $"<div class=\"note\">{Enc(f.Note)}</div>" : "").Append("</div>\n");
        html.Append("</section>\n");

        html.Append("<section class=\"charts\">\n");
        foreach (var s in report.Series) html.Append(Chart(s, report.Days));
        html.Append("</section>\n");

        html.Append("<section class=\"cols\">\n<div class=\"panel\"><h2>PLAYERS BY SIGN-IN</h2>")
            .Append(Table(["Provider", "Players"], report.Providers.Select(p => new[] { p.Label, Format(p.Count, "") })))
            .Append("<p class=\"note\">Players active in these days, by the account they signed in with. More than one: seen with two or more (linked accounts).</p></div>\n");
        html.Append("<div class=\"panel\"><h2>ONLINE NOW</h2>")
            .Append(Table(["", "Now"], [
                ["Lobbies open", Format(report.Live.Lobbies, "")], ["Listed lobbies", Format(report.Live.ListedLobbies, "")],
                ["Players joined", Format(report.Live.Guests, "")], ["Sign-ins waiting for a code", Format(report.Live.SignInsWaiting, "")],
                .. report.Live.LobbiesByVersion.Select(v => new[] { $"Lobbies · {v.Label}", Format(v.Count, "") }),
            ]))
            .Append("</div>\n</section>\n");

        html.Append("<div class=\"panel\"><h2>CLIENT VERSIONS</h2>")
            .Append(report.Versions.Count == 0 ? "<p class=\"dim\">None in these days.</p>"
                : Table(["Seen in", "Version", "Count"], report.Versions.Select(v => new[] { v.Group, v.Label, Format(v.Count, "") })))
            .Append("</div>\n");

        html.Append("<div class=\"panel\"><h2>REQUESTS BY ROUTE</h2>")
            .Append(Table(["Route", "All", "2xx", "101", "3xx", "4xx", "429", "5xx"], report.Routes.Select(r => new[]
            {
                r.Route, Format(r.Requests, ""), Format(r.Ok, ""), Format(r.Upgraded, ""), Format(r.Redirect, ""), Format(r.ClientError, ""),
                Format(r.Limited, ""), Format(r.ServerError, ""),
            }), numeric: true))
            .Append("<p class=\"note\">101: WebSockets (lobby hosts and players). Counted by route pattern; nothing about who asked.</p></div>\n");
        return Shell("Arcanum service metrics", html.ToString());
    }

    /// <summary>A line chart of a series, with each line's total in the legend and the day's value on hover.</summary>
    public static string Chart(MetricsSeries series, IReadOnlyList<string> days)
    {
        const int W = 640, H = 170, Left = 48, Right = 10, Top = 12, Bottom = 24;
        int n = days.Count;
        long max = Math.Max(1, series.Lines.SelectMany(l => l.Values).DefaultIfEmpty(0).Max());
        long top = series.Unit == "bytes" ? NiceBytes(max) : NiceCeiling(max);
        double X(int i) => n == 1 ? Left + (W - Left - Right) / 2.0 : Left + i * (W - Left - Right) / (double)(n - 1);
        double Y(long v) => Top + (H - Top - Bottom) * (1 - v / (double)top);
        var svg = new StringBuilder();
        svg.Append($"<svg viewBox=\"0 0 {W} {H}\" role=\"img\" aria-label=\"{Enc(series.Title)}, daily\">");
        for (int g = 0; g <= 2; g++)
        {
            long v = top * g / 2;
            double y = Y(v);
            svg.Append($"<line x1=\"{Left}\" x2=\"{W - Right}\" y1=\"{F(y)}\" y2=\"{F(y)}\" stroke=\"{LineSoft}\" stroke-width=\"1\"/>");
            svg.Append($"<text x=\"{Left - 6}\" y=\"{F(y + 4)}\" text-anchor=\"end\">{Enc(Format(v, series.Unit))}</text>");
        }
        foreach (int i in new[] { 0, n / 2, n - 1 }.Distinct())
            svg.Append($"<text x=\"{F(X(i))}\" y=\"{H - 6}\" text-anchor=\"{(i == 0 ? "start" : i == n - 1 ? "end" : "middle")}\">{Enc(days[i][5..])}</text>");
        for (int l = 0; l < series.Lines.Count; l++)
        {
            var line = series.Lines[l];
            string color = LineColors[l % LineColors.Length];
            var points = string.Join(' ', line.Values.Select((v, i) => $"{F(X(i))},{F(Y(v))}"));
            svg.Append($"<polyline points=\"{points}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"2\" stroke-linejoin=\"round\"/>");
            for (int i = 0; i < n; i++)
                svg.Append($"<circle cx=\"{F(X(i))}\" cy=\"{F(Y(line.Values[i]))}\" r=\"{(n > 40 ? 1.5 : 2.5)}\" fill=\"{color}\"><title>{Enc($"{days[i]} · {line.Label}: {Format(line.Values[i], series.Unit)}")}</title></circle>");
        }
        svg.Append("</svg>");
        var legend = string.Concat(series.Lines.Select((l, i) =>
            $"<span><i style=\"background:{LineColors[i % LineColors.Length]}\"></i>{Enc(l.Label)} <b>{(l.Kind switch { "highest" => "max ", "average" => "avg ", _ => "" })}{Enc(Format(l.Total, series.Unit))}</b></span>"));
        return $"<div class=\"panel chart\"><h2>{Enc(series.Title.ToUpperInvariant())}</h2><div class=\"legend\">{legend}</div>{svg}"
               + (series.Note.Length > 0 ? $"<p class=\"note\">{Enc(series.Note)}</p>" : "") + "</div>\n";
    }

    private static string Table(string[] head, IEnumerable<string[]> rows, bool numeric = false)
    {
        var html = new StringBuilder(numeric ? "<table class=\"num\"><tr>" : "<table><tr>");
        foreach (var h in head) html.Append("<th>").Append(Enc(h)).Append("</th>");
        html.Append("</tr>");
        foreach (var row in rows)
        {
            html.Append("<tr>");
            foreach (var cell in row) html.Append("<td>").Append(Enc(cell)).Append("</td>");
            html.Append("</tr>");
        }
        return html.Append("</table>").ToString();
    }

    private static long NiceCeiling(long max)
    {
        double step = Math.Pow(10, Math.Floor(Math.Log10(max)));
        foreach (var m in new[] { 1, 2, 5, 10 })
            if (m * step >= max) return (long)Math.Max(1, m * step);
        return max;
    }

    /// <summary>A round top for a byte axis: a round number of KB, MB or GB.</summary>
    private static long NiceBytes(long max)
    {
        long unit = 1;
        while (max / unit >= 1024 && unit < 1L << 30) unit <<= 10;
        return NiceCeiling((max + unit - 1) / unit) * unit;
    }

    public static string Format(long value, string unit) => unit switch
    {
        "bytes" when value >= 1L << 30 => $"{value / (double)(1L << 30):0.#} GB",
        "bytes" when value >= 1L << 20 => $"{value / (double)(1L << 20):0.#} MB",
        "bytes" when value >= 1L << 10 => $"{value / 1024.0:0.#} KB",
        "bytes" => $"{value} B",
        _ => value.ToString("N0", CultureInfo.InvariantCulture),
    };

    private static string Duration(long seconds) =>
        seconds >= 86400 ? $"{seconds / 86400}d {seconds % 86400 / 3600}h" : seconds >= 3600 ? $"{seconds / 3600}h {seconds % 3600 / 60}m" : $"{seconds / 60}m";

    private static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Enc(string text) => WebUtility.HtmlEncode(text);

    private static string Shell(string title, string body) => $$"""
        <!doctype html>
        <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <meta name="robots" content="noindex, nofollow"><title>{{Enc(title)}}</title>
        <style>
          :root { color-scheme: dark; }
          body { margin: 0; background: #0d0b14; color: {{Text}}; font: 16px/1.5 system-ui, sans-serif; }
          main { width: min(1100px, calc(100vw - 40px)); margin: 36px auto 64px; }
          header { display: flex; justify-content: space-between; align-items: baseline; }
          h1 { font-size: 30px; letter-spacing: .08em; margin: 0 0 8px; color: #e9c46a; }
          h2 { font-size: 15px; letter-spacing: .12em; margin: 0 0 10px; color: #e9c46a; }
          a, .link { color: #b9a6ff; }
          .dim { color: {{Dim}}; margin: 0 0 10px; } .note { color: {{Dim}}; font-size: 13px; margin: 8px 0 0; }
          .error { color: {{Bad}}; }
          nav { margin: 0 0 22px; color: {{Dim}}; } nav a, nav span { margin-right: 12px; } nav .on { color: {{Gold}}; font-weight: 600; }
          .tiles { display: grid; grid-template-columns: repeat(auto-fill, minmax(165px, 1fr)); gap: 12px; margin-bottom: 18px; }
          .tile, .panel { background: #1b1726; border: 1px solid #5b4a86; border-radius: 10px; padding: 14px 16px; box-sizing: border-box; }
          .tile .value { font: 600 26px/1.2 system-ui, sans-serif; color: {{Gold}}; }
          .tile .label { color: {{Text}}; font-size: 14px; } .tile .note { margin-top: 2px; }
          .charts { display: grid; grid-template-columns: repeat(auto-fill, minmax(480px, 1fr)); gap: 14px; margin-bottom: 14px; }
          .panel { margin-bottom: 14px; } .charts .panel { margin: 0; }
          .cols { display: grid; grid-template-columns: repeat(auto-fit, minmax(320px, 1fr)); gap: 14px; }
          .legend { display: flex; flex-wrap: wrap; gap: 4px 16px; font-size: 14px; margin-bottom: 6px; }
          .legend i { display: inline-block; width: 10px; height: 10px; border-radius: 2px; margin-right: 6px; }
          .legend b { color: {{Gold}}; font-weight: 600; }
          svg { width: 100%; height: auto; display: block; } svg text { fill: {{Dim}}; font: 11px system-ui, sans-serif; }
          table { border-collapse: collapse; width: 100%; font-size: 14px; }
          th { text-align: left; color: {{Dim}}; font-weight: 500; border-bottom: 1px solid {{LineSoft}}; padding: 4px 8px; }
          td { padding: 4px 8px; border-bottom: 1px solid rgba(226,176,74,.12); }
          table.num td:not(:first-child), table.num th:not(:first-child) { text-align: right; font-variant-numeric: tabular-nums; }
          td:first-child { font-family: ui-monospace, monospace; font-size: 13px; }
          .login { display: flex; gap: 10px; max-width: 520px; }
          input { flex: 1; padding: 10px 12px; font: 16px system-ui, sans-serif; background: #1b1726; color: inherit; border: 1px solid #5b4a86; border-radius: 10px; }
          button { padding: 10px 18px; font: 600 16px system-ui, sans-serif; color: #1b1300; background: #e9c46a; border: 0; border-radius: 10px; cursor: pointer; }
          button.link { background: none; padding: 0; font-weight: 400; text-decoration: underline; }
        </style></head>
        <body><main>
        {{body}}
        </main></body></html>
        """;
}
