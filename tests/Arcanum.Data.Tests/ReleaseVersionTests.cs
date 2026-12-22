// SPDX-License-Identifier: AGPL-3.0-or-later
using Xunit;

namespace Arcanum.Data.Tests;

public class ReleaseVersionTests
{
    [Fact]
    public void ReleasesComeInTheOrderTheyArePublished()
    {
        var published = new[] { "0.9.0", "0.72.0", "0.73.0-dev.1", "0.73.0-dev.2", "0.73.0-dev.10", "0.73.0", "0.73.1-dev.1", "0.74.0-dev.1", "1.0.0" };
        var sorted = Enumerable.Reverse(published).Select(v => ReleaseVersion.Parse(v)!).Order().Select(v => v.ToString());
        Assert.Equal(published, sorted);
        Assert.True(ReleaseVersion.Parse("0.73.0")! > ReleaseVersion.Parse("0.73.0-dev.99")!);
    }

    [Theory]
    [InlineData("v0.73.0", false)]
    [InlineData("0.73.0", false)]
    [InlineData("0.73.0-dev.4", true)]
    public void TagsAndVersionsAreRead(string text, bool development) => Assert.Equal(development, ReleaseVersion.Parse(text)?.IsDevelopment);

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("latest")]
    [InlineData("0.73.0-beta.1")]
    [InlineData("0.73.0-dev")]
    [InlineData("0.73.0-dev.99999999999")]
    public void AnythingElseIsNoVersion(string? text) => Assert.Null(ReleaseVersion.Parse(text));
}
