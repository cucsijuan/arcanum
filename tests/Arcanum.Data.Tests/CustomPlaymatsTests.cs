// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Play;

namespace Arcanum.Data.Tests;

public class CustomPlaymatsTests
{
    [Fact]
    public void APictureIsAddedOnce()
    {
        var once = CustomPlaymats.Add(new[] { "/a.png" }, "/b.png");
        Assert.Equal(new[] { "/a.png", "/b.png" }, once);
        Assert.Equal(once, CustomPlaymats.Add(once, "/a.png"));
    }

    [Fact]
    public void APictureWhoseFileIsGoneLeavesTheListAndTheSeats()
    {
        var (pictures, seats) = CustomPlaymats.Refresh(new[] { "/a.png", "/b.png" }, new[] { "custom:/a.png", "custom:/b.png" }, path => path == "/b.png");
        Assert.Equal(new[] { "/b.png" }, pictures);
        Assert.Equal(new[] { "grid", "custom:/b.png" }, seats);
    }

    [Fact]
    public void APictureInUseThatWasNeverListedJoinsTheList()
    {
        var (pictures, seats) = CustomPlaymats.Refresh(Array.Empty<string>(), new[] { "custom:/a.png", "ocean" }, _ => true);
        Assert.Equal(new[] { "/a.png" }, pictures);
        Assert.Equal(new[] { "custom:/a.png", "ocean" }, seats);
    }

    [Theory]
    [InlineData("/home/me/My mat.v2.png", "My mat.v2")]
    [InlineData(@"C:\Pictures\forest.jpg", "forest")]
    [InlineData("/x/.png", ".png")]
    public void APictureIsNamedAfterItsFile(string path, string name) => Assert.Equal(name, CustomPlaymats.NameOf(path));
}
