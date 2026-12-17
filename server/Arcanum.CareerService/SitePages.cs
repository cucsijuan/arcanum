// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Arcanum.CareerService;

/// <summary>The site's own pages: what Arcanum is (the home page) and the privacy policy. Google's sign-in needs both on this domain.</summary>
public sealed class SiteOptions
{
    /// <summary>Google's site verification code (the meta tag's content), when the domain is being verified for the sign-in.</summary>
    public string GoogleVerification { get; set; } = "";
}

public static partial class SitePages
{
    public const string GameUrl = "https://cucsijuan.itch.io/arcanum";
    public const string SourceUrl = "https://github.com/cucsijuan/arcanum";
    public const string IssuesUrl = "https://github.com/cucsijuan/arcanum/issues";

    public static string Home(string googleVerification = "")
    {
        string meta = googleVerification.Length > 0
            ? $"<meta name=\"google-site-verification\" content=\"{WebUtility.HtmlEncode(googleVerification)}\">"
            : "";
        return Shell("Arcanum", meta, $"""
            <h1>ARCANUM</h1>
            <p class="lead">A free, open-source tabletop card game. Play against the computer, or with friends on the internet.</p>
            <ul class="links">
              <li><a href="{GameUrl}">Download the game</a></li>
              <li><a href="{SourceUrl}">Source code</a> (AGPL-3.0)</li>
              <li><a href="privacy">Privacy policy</a></li>
              <li><a href="{IssuesUrl}">Questions and requests</a></li>
            </ul>
            """);
    }

    private static string? _privacy;

    /// <summary>The privacy policy (docs/privacy.md, built into the service) as a page.</summary>
    public static string Privacy()
    {
        if (_privacy is not null) return _privacy;
        using var stream = typeof(SitePages).Assembly.GetManifestResourceStream("privacy.md")
            ?? throw new InvalidOperationException("The privacy policy isn't built into the service.");
        using var reader = new StreamReader(stream);
        return _privacy = Shell("Arcanum privacy policy", "", Markdown(reader.ReadToEnd()) + "<p class=\"back\"><a href=\"/\">Arcanum</a></p>");
    }

    /// <summary>
    /// The little Markdown the policy uses: headings, paragraphs, lists (an item may go on over indented lines), bold,
    /// code and links (written as [text](url), or a bare https address).
    /// </summary>
    public static string Markdown(string text)
    {
        var html = new StringBuilder();
        var paragraph = new List<string>();
        var item = new List<string>();
        bool inList = false;
        void EndItem()
        {
            if (item.Count > 0) html.Append("<li>").Append(Inline(string.Join(' ', item))).Append("</li>\n");
            item.Clear();
        }
        void EndParagraph()
        {
            if (paragraph.Count > 0) html.Append("<p>").Append(Inline(string.Join(' ', paragraph))).Append("</p>\n");
            paragraph.Clear();
        }
        void EndList()
        {
            EndItem();
            if (inList) html.Append("</ul>\n");
            inList = false;
        }
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0) { EndParagraph(); EndList(); continue; }
            var heading = HeadingLine().Match(line);
            if (heading.Success)
            {
                EndParagraph();
                EndList();
                int level = heading.Groups[1].Length;
                html.Append($"<h{level}>").Append(Inline(heading.Groups[2].Value)).Append($"</h{level}>\n");
                continue;
            }
            if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                EndParagraph();
                EndItem();
                if (!inList) html.Append("<ul>\n");
                inList = true;
                item.Add(line[2..].Trim());
                continue;
            }
            if (inList && raw.StartsWith("  ")) { item.Add(line.Trim()); continue; }
            EndList();
            paragraph.Add(line.Trim());
        }
        EndParagraph();
        EndList();
        return html.ToString();
    }

    private static string Inline(string text)
    {
        var codes = new List<string>();
        // Code first, kept apart so nothing inside it is read as anything else.
        text = CodeSpan().Replace(text, m => { codes.Add(m.Groups[1].Value); return $"\u0001{codes.Count - 1}\u0002"; });
        text = WebUtility.HtmlEncode(text);
        text = Link().Replace(text, m => $"<a href=\"{m.Groups[2].Value}\">{m.Groups[1].Value}</a>");
        text = BareUrl().Replace(text, m => $"<a href=\"{m.Value}\">{m.Value}</a>");
        text = Bold().Replace(text, "<strong>$1</strong>");
        return CodeMark().Replace(text, m => $"<code>{WebUtility.HtmlEncode(codes[int.Parse(m.Groups[1].Value)])}</code>");
    }

    [GeneratedRegex(@"^(#{1,3})\s+(.*)$")] private static partial Regex HeadingLine();
    [GeneratedRegex(@"`([^`]+)`")] private static partial Regex CodeSpan();
    [GeneratedRegex("\u0001(\\d+)\u0002")] private static partial Regex CodeMark();
    [GeneratedRegex(@"\[([^\]]+)\]\((https?://[^\s)]+)\)")] private static partial Regex Link();
    [GeneratedRegex(@"(?<![""=>])\bhttps?://[^\s<]+[^\s<.,;:)]")] private static partial Regex BareUrl();
    [GeneratedRegex(@"\*\*(.+?)\*\*")] private static partial Regex Bold();

    private static string Shell(string title, string head, string body) => $$"""
        <!doctype html>
        <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        {{head}}<title>{{WebUtility.HtmlEncode(title)}}</title>
        <style>
          :root { color-scheme: dark; }
          body { margin: 0; background: #0d0b14; color: #ece8f4; font: 17px/1.6 system-ui, sans-serif; }
          main { width: min(760px, calc(100vw - 40px)); margin: 48px auto 64px; }
          h1 { font-size: 30px; letter-spacing: .08em; margin: 0 0 18px; color: #e9c46a; }
          h2 { font-size: 21px; margin: 32px 0 8px; color: #e9c46a; }
          a { color: #b9a6ff; }
          code { font: 15px ui-monospace, monospace; background: #1b1726; padding: 1px 5px; border-radius: 4px; }
          .lead { font-size: 20px; }
          .links { padding-left: 20px; } .links li { margin: 6px 0; }
          .back { margin-top: 40px; }
        </style></head>
        <body><main>
        {{body}}
        </main></body></html>
        """;
}
