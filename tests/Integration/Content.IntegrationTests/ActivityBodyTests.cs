using System.Text.Json.Nodes;
using Content.Domain;
using Content.Domain.Bodies;

namespace Content.IntegrationTests;

/// <summary>ADR-002 F4: package paths, activity bodies and template games.</summary>
public sealed class ActivityBodyTests
{
    private static string[] Codes(BodyIssueList issues, BodyIssueLevel level) => issues.Items.Where(i => i.Level == level).Select(i => i.Code).ToArray();

    [Theory]
    [InlineData("index.html", "index.html")]
    [InlineData("js\\app.js", "js/app.js")]
    [InlineData("../x.js", null)]
    [InlineData("/etc/passwd", null)]
    [InlineData("a//b.js", null)]
    [InlineData("C:/x.js", null)]
    public void Only_safe_relative_paths_are_kept(string name, string? expected) => Assert.Equal(expected, PackageRules.SafePath(name));

    [Fact]
    public void Template_games_check_their_own_fields()
    {
        Assert.Empty(ActivityBodies.Game(JsonNode.Parse("""{"template":"memory","pairs":[{"a":"1/2","b":"0,5"},{"a":"1/4","b":"0,25"}]}""")).Items);
        Assert.Equal(new[] { "Game.Items" }, Codes(ActivityBodies.Game(JsonNode.Parse("""{"template":"memory","pairs":[{"a":"1/2","b":"0,5"}]}""")), BodyIssueLevel.Completeness));
        Assert.Empty(ActivityBodies.Game(JsonNode.Parse("""{"template":"wordSearch","size":10,"words":["kesir","payda","pay"]}""")).Items);
        Assert.Equal(new[] { "Game.Word", "Game.WordTaken" }, Codes(ActivityBodies.Game(JsonNode.Parse("""{"template":"wordSearch","words":["ab","kesir","KESİR"]}""")), BodyIssueLevel.Structure));
        Assert.Equal(new[] { "Game.Template" }, Codes(ActivityBodies.Game(JsonNode.Parse("""{"template":"tetris"}""")), BodyIssueLevel.Structure));
        Assert.Equal(new[] { "Html5.Ratio" }, Codes(ActivityBodies.Html5(JsonNode.Parse($$"""{"assetId":"{{Guid.NewGuid()}}","aspectRatio":"21:9"}""")), BodyIssueLevel.Structure));
    }
}
