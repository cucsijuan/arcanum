// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Arcanum.CareerService;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Arcanum.Service.Tests;

/// <summary>The career service's sign-in links: the code, the provider's authorization page, and the answer the device takes.</summary>
public class SignInLinksTests
{
    /// <summary>Stands in for a provider's token endpoint: records the form it was sent and answers with a fixed body.</summary>
    private sealed class FakeTokens(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public readonly List<string> Forms = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Forms.Add(await request.Content!.ReadAsStringAsync(cancel));
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private const string GoogleCallback = "https://svc.test/link/google/callback";

    private static SignInLinks Links(HttpMessageHandler google)
    {
        var discordOptions = Options.Create(new DiscordOptions
        {
            ClientId = "did", ClientSecret = "dsec", LinkRedirectUri = "https://svc.test/link/callback", LinkPage = "https://svc.test/link",
        });
        var googleOptions = Options.Create(new GoogleOptions { ClientId = "cid", ClientSecret = "sec", LinkRedirectUri = GoogleCallback });
        return new SignInLinks(
            new DiscordAuth(new HttpClient(new FakeTokens(HttpStatusCode.OK, "{}")), discordOptions, NullLogger<DiscordAuth>.Instance),
            new GoogleAuth(new HttpClient(google), googleOptions, NullLogger<GoogleAuth>.Instance),
            discordOptions, TimeProvider.System);
    }

    /// <summary>The parameters of a query string or a form, decoded.</summary>
    private static Dictionary<string, string> Params(string text) =>
        text.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));

    private static int? StatusOf(IResult result) => Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode;

    private static string Challenge(string verifier) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [Fact]
    public void A_Google_link_opens_Google_with_its_state_and_the_PKCE_challenge()
    {
        var links = Links(new FakeTokens(HttpStatusCode.OK, "{}"));
        var url = links.AuthorizeUrl(links.Start(SignInProvider.Google).Code)!;

        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth", url);
        Assert.Contains("client_id=cid", url);
        Assert.Contains("scope=openid%20profile", url);
        Assert.Contains($"redirect_uri={Uri.EscapeDataString(GoogleCallback)}", url);
        Assert.Contains("code_challenge_method=S256", url);
        Assert.Contains("access_type=offline", url);
    }

    [Fact]
    public void A_Discord_link_opens_Discord()
    {
        var links = Links(new FakeTokens(HttpStatusCode.OK, "{}"));
        var url = links.AuthorizeUrl(links.Start(SignInProvider.Discord).Code)!;

        Assert.StartsWith("https://discord.com/oauth2/authorize", url);
    }

    [Fact]
    public void A_typed_code_is_accepted_in_any_case_and_with_or_without_the_dash()
    {
        Assert.Equal("ABCD2345", SignInLinks.Normalize("abcd-2345"));
        Assert.Equal("ABCD2345", SignInLinks.Normalize("abcd 2345"));
        Assert.Null(SignInLinks.Normalize("ABCD-234"));
        Assert.Null(SignInLinks.Normalize("ABCD-2340"));

        var links = Links(new FakeTokens(HttpStatusCode.OK, "{}"));
        var code = links.Start(SignInProvider.Google).Code;
        Assert.NotNull(links.AuthorizeUrl(code.ToLowerInvariant()));
        Assert.NotNull(links.AuthorizeUrl(code.Replace("-", "")));
    }

    [Fact]
    public void Before_the_provider_answers_the_device_is_told_to_wait()
    {
        var links = Links(new FakeTokens(HttpStatusCode.OK, "{}"));
        var start = links.Start(SignInProvider.Google);

        Assert.Equal(202, StatusOf(links.Poll(new LinkPoll(start.DeviceToken))));
    }

    [Fact]
    public async Task A_Google_answer_gives_the_device_its_tokens_once()
    {
        var google = new FakeTokens(HttpStatusCode.OK, "{\"access_token\":\"a\",\"refresh_token\":\"r\",\"expires_in\":3599,\"id_token\":\"i\"}");
        var links = Links(google);
        var start = links.Start(SignInProvider.Google);
        var query = new Uri(links.AuthorizeUrl(start.Code)!).Query;

        Assert.True(await links.Complete(SignInProvider.Google, Params(query)["state"], "the-code", null, CancellationToken.None));

        var sent = Params(Assert.Single(google.Forms));
        Assert.Equal("authorization_code", sent["grant_type"]);
        Assert.Equal("the-code", sent["code"]);
        Assert.Equal("cid", sent["client_id"]);
        Assert.Equal("sec", sent["client_secret"]);
        Assert.Equal(GoogleCallback, sent["redirect_uri"]);
        Assert.False(string.IsNullOrEmpty(sent["code_verifier"]));
        Assert.Equal(Params(query)["code_challenge"], Challenge(sent["code_verifier"]));

        var answer = links.Poll(new LinkPoll(start.DeviceToken));
        Assert.Equal(200, StatusOf(answer));
        Assert.Equal(new SignInTokens("a", "r", 3599, "i"), Assert.IsType<SignInTokens>(Assert.IsAssignableFrom<IValueHttpResult>(answer).Value));
        Assert.Equal(404, StatusOf(links.Poll(new LinkPoll(start.DeviceToken))));
    }

    [Fact]
    public async Task A_Discord_answer_does_not_complete_a_Google_link()
    {
        var links = Links(new FakeTokens(HttpStatusCode.OK, "{}"));
        var start = links.Start(SignInProvider.Google);
        var state = Params(new Uri(links.AuthorizeUrl(start.Code)!).Query)["state"];

        Assert.False(await links.Complete(SignInProvider.Discord, state, "the-code", null, CancellationToken.None));
        Assert.Equal(202, StatusOf(links.Poll(new LinkPoll(start.DeviceToken))));
    }

    [Fact]
    public async Task A_Google_answer_without_an_ID_token_refuses_the_link()
    {
        var google = new FakeTokens(HttpStatusCode.OK, "{\"access_token\":\"a\",\"refresh_token\":\"r\",\"expires_in\":3599}");
        var links = Links(google);
        var start = links.Start(SignInProvider.Google);
        var state = Params(new Uri(links.AuthorizeUrl(start.Code)!).Query)["state"];

        Assert.True(await links.Complete(SignInProvider.Google, state, "the-code", null, CancellationToken.None));
        Assert.Equal(401, StatusOf(links.Poll(new LinkPoll(start.DeviceToken))));
    }

    [Fact]
    public async Task A_cancelled_Google_sign_in_refuses_the_link_without_asking_Google()
    {
        var google = new FakeTokens(HttpStatusCode.OK, "{}");
        var links = Links(google);
        var start = links.Start(SignInProvider.Google);
        var state = Params(new Uri(links.AuthorizeUrl(start.Code)!).Query)["state"];

        Assert.True(await links.Complete(SignInProvider.Google, state, null, "access_denied", CancellationToken.None));
        Assert.Equal(401, StatusOf(links.Poll(new LinkPoll(start.DeviceToken))));
        Assert.Empty(google.Forms);
    }
}
