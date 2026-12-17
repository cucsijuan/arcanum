// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Text;
using System.Text.Json;
using Arcanum.Net.Services;

namespace Arcanum.Net.Tests;

public class GoogleSignInTests
{
    /// <summary>Stands in for the career service's Google links: answers the start, each poll with the next status in turn, and the refresh.</summary>
    private sealed class FakeGoogle(params HttpStatusCode[] polls) : HttpMessageHandler
    {
        public readonly List<(string Path, string Body)> Requests = new();
        public HttpStatusCode StartAnswer = HttpStatusCode.OK;
        public HttpStatusCode RefreshAnswer = HttpStatusCode.OK;
        private int _poll;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel);
            Requests.Add((request.RequestUri!.PathAndQuery, body));
            switch (request.RequestUri.AbsolutePath)
            {
                case "/auth/link":
                    return Json(StartAnswer,
                        "{\"code\":\"ABCD-2345\",\"deviceToken\":\"secret\",\"url\":\"https://svc.test/link\",\"expiresIn\":600,\"interval\":1}");
                case "/auth/google/refresh":
                    return Json(RefreshAnswer, RefreshAnswer == HttpStatusCode.OK
                        ? "{\"accessToken\":\"at\",\"refreshToken\":\"old\",\"expiresIn\":3600,\"idToken\":\"i2\"}"
                        : "{\"error\":\"google_refused\"}");
                default:
                    var status = polls[Math.Min(_poll++, polls.Length - 1)];
                    return Json(status, status == HttpStatusCode.OK
                        ? "{\"accessToken\":\"a\",\"refreshToken\":\"r\",\"expiresIn\":3600,\"idToken\":\"i\"}"
                        : "{\"status\":\"pending\"}");
            }
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private static GoogleSignIn SignIn(FakeGoogle fake) =>
        new(new HttpClient(fake) { BaseAddress = new Uri("https://svc.test/") });

    private static CancellationToken Patience() => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

    private static string Jwt(string payloadJson) =>
        "eyJhbGciOiJSUzI1NiJ9." + Convert.ToBase64String(Encoding.UTF8.GetBytes(payloadJson)).TrimEnd('=').Replace('+', '-').Replace('/', '_')
        + ".signature";

    [Fact]
    public async Task With_a_browser_the_game_opens_the_link_page_with_the_code_and_waits_for_the_answer()
    {
        var fake = new FakeGoogle(HttpStatusCode.Accepted, HttpStatusCode.OK);
        var opened = new List<string>();
        var shown = new List<SignInCode>();
        var tokens = await SignIn(fake).SignInAsync(url => opened.Add(url), code => shown.Add(code), Patience());

        Assert.Equal(new SignInTokens("a", "r", 3600, "i"), tokens);
        Assert.Equal(new[] { "https://svc.test/link/go?code=ABCD-2345" }, opened);
        Assert.Empty(shown);
        Assert.Equal(new[] { "/auth/link?provider=google", "/auth/link/poll", "/auth/link/poll" }, fake.Requests.Select(r => r.Path));
    }

    [Fact]
    public async Task Without_a_browser_the_code_and_the_page_are_shown_and_nothing_is_opened()
    {
        var fake = new FakeGoogle(HttpStatusCode.OK);
        SignInCode? shown = null;
        var tokens = await SignIn(fake).SignInAsync(null, code => shown = code, Patience());

        Assert.Equal(new SignInTokens("a", "r", 3600, "i"), tokens);
        Assert.Equal(new SignInCode("ABCD-2345", "https://svc.test/link", TimeSpan.FromMinutes(10)), shown);
        Assert.Equal(new[] { "/auth/link?provider=google", "/auth/link/poll" }, fake.Requests.Select(r => r.Path));
    }

    [Fact]
    public async Task A_service_without_google_sign_in_says_so()
    {
        var fake = new FakeGoogle { StartAnswer = HttpStatusCode.ServiceUnavailable };
        await Assert.ThrowsAsync<InvalidOperationException>(() => SignIn(fake).SignInAsync(_ => { }, _ => { }, Patience()));
    }

    [Fact]
    public async Task A_refused_or_expired_google_sign_in_is_refused()
    {
        foreach (var answer in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.NotFound })
        {
            var fake = new FakeGoogle(answer);
            await Assert.ThrowsAsync<SignInRefusedException>(() => SignIn(fake).SignInAsync(_ => { }, _ => { }, Patience()));
        }
    }

    [Fact]
    public async Task A_refresh_sends_the_refresh_token_to_the_service_and_gets_a_new_ID_token()
    {
        var fake = new FakeGoogle();
        var tokens = await SignIn(fake).RefreshAsync("old", CancellationToken.None);

        Assert.Equal(new SignInTokens("at", "old", 3600, "i2"), tokens);
        var (path, body) = Assert.Single(fake.Requests);
        Assert.Equal("/auth/google/refresh", path);
        Assert.Equal("old", JsonDocument.Parse(body).RootElement.GetProperty("refreshToken").GetString());
    }

    [Fact]
    public async Task A_refused_refresh_asks_to_sign_in_again()
    {
        var fake = new FakeGoogle { RefreshAnswer = HttpStatusCode.Unauthorized };
        await Assert.ThrowsAsync<SignInRefusedException>(() => SignIn(fake).RefreshAsync("old", CancellationToken.None));
    }

    [Fact]
    public void The_name_comes_from_the_ID_token_or_else_the_given_name()
    {
        Assert.Equal("Ana", GoogleSignIn.NameOf(Jwt("{\"name\":\"Ana\"}")));
        Assert.Equal("Luz", GoogleSignIn.NameOf(Jwt("{\"given_name\":\"Luz\"}")));
    }

    [Fact]
    public void Garbage_or_no_ID_token_has_no_name()
    {
        Assert.Null(GoogleSignIn.NameOf(null));
        Assert.Null(GoogleSignIn.NameOf("garbage"));
        Assert.Null(GoogleSignIn.NameOf("two.parts"));
        Assert.Null(GoogleSignIn.NameOf("a.!!!.c"));
    }
}
