// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.CareerService;
using Xunit;

namespace Arcanum.Service.Tests;

public class SitePagesTests
{
    [Fact]
    public void The_privacy_policy_is_the_repositorys_own_built_into_the_service()
    {
        var page = SitePages.Privacy();
        Assert.Contains("<h1>Arcanum privacy policy</h1>", page);
        Assert.Contains("<h2>Signing in</h2>", page);
        Assert.Contains("<code>openid</code>", page);
        Assert.DoesNotContain("**", page);
    }

    [Fact]
    public void The_home_page_links_the_game_its_source_and_the_privacy_policy()
    {
        var page = SitePages.Home();
        Assert.Contains($"href=\"{SitePages.GameUrl}\"", page);
        Assert.Contains($"href=\"{SitePages.SourceUrl}\"", page);
        Assert.Contains("href=\"privacy\"", page);
        Assert.DoesNotContain("google-site-verification", page);
    }

    [Fact]
    public void The_home_page_carries_the_site_verification_code_when_there_is_one()
    {
        Assert.Contains("<meta name=\"google-site-verification\" content=\"a&lt;b\">", SitePages.Home("a<b"));
    }

    [Fact]
    public void Markdown_makes_headings_paragraphs_lists_bold_code_and_links()
    {
        var html = SitePages.Markdown("""
            # Title

            One line
            and its next line.

            - **Bold** item with `a <code>`
              going on here
            - see [the page](https://example.test/a) or https://example.test/b.
            """);
        Assert.Contains("<h1>Title</h1>", html);
        Assert.Contains("<p>One line and its next line.</p>", html);
        Assert.Contains("<li><strong>Bold</strong> item with <code>a &lt;code&gt;</code> going on here</li>", html);
        Assert.Contains("<a href=\"https://example.test/a\">the page</a>", html);
        Assert.Contains("<a href=\"https://example.test/b\">https://example.test/b</a>.", html);
        Assert.Equal(1, html.Split("<ul>").Length - 1);
    }
}
