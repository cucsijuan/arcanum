// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Limited;

namespace Arcanum.Data.Tests;

public class SetPackTests
{
    [Fact]
    public void APackPictureIsReadWithItsSeals()
    {
        var set = SetDefinition.Parse("""{"code":"abc","name":"Sample","pack":{"image":"https://example.invalid/pack.jpg","seals":[0.09,0.08]}}""");

        Assert.Equal("https://example.invalid/pack.jpg", set.PackImage);
        Assert.Equal((0.09, 0.08), set.PackImageSeals);
    }

    [Fact]
    public void ThePackPictureIsOptionalAndSealsHaveDefaults()
    {
        var plain = SetDefinition.Parse("""{"code":"abc","name":"Sample"}""");
        var noSeals = SetDefinition.Parse("""{"code":"abc","name":"Sample","pack":{"image":"https://example.invalid/pack.jpg"}}""");

        Assert.Null(plain.PackImage);
        Assert.Equal((0.07, 0.06), plain.PackImageSeals);
        Assert.Equal((0.07, 0.06), noSeals.PackImageSeals);
    }

    [Fact]
    public void PacksWithSeveralPicturesTakeThemInTurn()
    {
        var set = SetDefinition.Parse("""{"code":"abc","name":"Sample","pack":{"images":["https://example.invalid/a.jpg","art/b.webp",7],"seals":[0.09,0.08]}}""", "module");

        var file = Path.GetFullPath(Path.Combine("module", "art", "b.webp"));
        Assert.Equal(new[] { "https://example.invalid/a.jpg", file }, set.PackImages);
        Assert.Equal("https://example.invalid/a.jpg", set.PackImage);
        Assert.Equal(file, set.PackImageOf(3));
        Assert.Equal(set.PackImage, set.PackImageOf(4));
        Assert.Null(SetDefinition.Parse("""{"code":"abc","name":"Sample"}""").PackImageOf(1));
    }

    [Fact]
    public void APackPictureOutsideTheModuleIsLeftOut() =>
        Assert.Empty(SetDefinition.Parse("""{"code":"abc","name":"Sample","pack":{"image":"../other.png"}}""", "module").PackImages);

    [Theory]
    [InlineData("""{"code":"abc","name":"Sample","pack":"https://example.invalid/pack.jpg"}""")]
    [InlineData("""{"code":"abc","name":"Sample","pack":{"image":42,"seals":0.1}}""")]
    [InlineData("""{"code":"abc","name":"Sample","pack":{"image":"x","seals":["a","b"]}}""")]
    [InlineData("""{"code":"abc","name":"Sample","pack":{"image":"x","seals":[0.1]}}""")]
    public void AMalformedPackIsIgnoredNotFatal(string json)
    {
        var set = SetDefinition.Parse(json);

        Assert.Equal("abc", set.Code);
        Assert.Equal((0.07, 0.06), set.PackImageSeals);
    }

    [Fact]
    public void SealsAreKeptInRange()
    {
        var set = SetDefinition.Parse("""{"code":"abc","name":"Sample","pack":{"image":"x","seals":[1.2,-0.5]}}""");

        Assert.Equal((0.3, 0.0), set.PackImageSeals);
    }

    [Fact]
    public void ScenesAreReadRowByRowWithEveryNumberOfAPlace()
    {
        var set = SetDefinition.Parse("""{"code":"abc","name":"Sample","scenes":[{"name":"The View","columns":2,"cards":["10","11",["12","40"],"13"]}]}""");

        var scene = Assert.Single(set.Scenes);
        Assert.Equal("The View", scene.Name);
        Assert.Equal(2, scene.Rows);
        Assert.Equal(new[] { "12", "40" }, scene.Cells[2]);
        Assert.Equal(new[] { "13" }, scene.Cells[3]);
        Assert.Empty(SetDefinition.Parse("""{"code":"abc","name":"Sample"}""").Scenes);
    }

    [Theory]
    [InlineData("""{"code":"abc","name":"Sample","scenes":[{"columns":2,"cards":["1","2"]}]}""")]
    [InlineData("""{"code":"abc","name":"Sample","scenes":[{"name":"X","columns":2,"cards":[]}]}""")]
    [InlineData("""{"code":"abc","name":"Sample","scenes":[{"name":"X","columns":0,"cards":["1"]}]}""")]
    public void AMalformedSceneIsAnError(string json) => Assert.Throws<FormatException>(() => SetDefinition.Parse(json));

    private static string WithFront(string front) =>
        """{"code":"abc","name":"Sample","boosters":{"premium":{"name":"Premium Booster","sheets":{"all":{"set":"abc"}},"slots":[{"count":1,"sheets":{"all":1}}],"pack":{"image":"https://example.invalid/card.jpg","front":FRONT}}}}""".Replace("FRONT", front);

    /// <summary>A booster sold on a hanging card says which parts of its picture make the pack's front.</summary>
    [Fact]
    public void ABoosterKindMayMakeItsPackFromPartsOfThePicture()
    {
        var front = SetDefinition.Parse(WithFront("""{"color":"#583a2c","parts":[{"from":[0.3,0.2,0.4,0.5],"to":[0,0.25,1,0.5],"fade":0.08},{"from":[0,0,1,0.1],"to":[0,0.8,1,0.1]}]}"""))
            .Boosters["premium"].PackFront;

        Assert.NotNull(front);
        Assert.Equal("#583a2c", front.Color);
        Assert.Equal(new[] { new PackPart((0.3, 0.2, 0.4, 0.5), (0, 0.25, 1, 0.5), 0.08), new PackPart((0, 0, 1, 0.1), (0, 0.8, 1, 0.1), 0) }, front.Parts);
    }

    /// <summary>A hanging box photographed at an angle gives the four corners of its front.</summary>
    [Fact]
    public void APartOfThePackFrontMayBeAFaceSeenAtAnAngle()
    {
        var part = SetDefinition.Parse(WithFront("""{"color":"#583a2c","parts":[{"corners":[[0.1,0.2],[0.9,0.25],[0.85,0.95],[0.15,0.9]],"to":[0,0.12,1,0.78]}]}"""))
            .Boosters["premium"].PackFront!.Parts.Single();

        Assert.Equal(new[] { (0.1, 0.2), (0.9, 0.25), (0.85, 0.95), (0.15, 0.9) }, part.Corners);
        Assert.Equal((0, 0.12, 1, 0.78), part.To);
    }

    [Theory]
    [InlineData("""{"color":"#583a2c","parts":[{"corners":[[0,0],[1,0],[1,1]],"to":[0,0,1,1]}]}""")]
    [InlineData("""{"color":"#583a2c","parts":[{"corners":[[0,0],[800,0],[800,900],[0,900]],"to":[0,0,1,1]}]}""")]
    [InlineData("""{"parts":[]}""")]
    [InlineData("""{"color":"brown","parts":[]}""")]
    [InlineData("""{"color":"#583a2c","parts":[{"from":[0,0,1],"to":[0,0,1,1]}]}""")]
    [InlineData("""{"color":"#583a2c","parts":[{"from":[0,0,355,326],"to":[0,0,1,1]}]}""")]
    public void APackFrontThatDoesNotMakeSenseIsAnError(string front) =>
        Assert.Throws<FormatException>(() => SetDefinition.Parse(WithFront(front)));
}
