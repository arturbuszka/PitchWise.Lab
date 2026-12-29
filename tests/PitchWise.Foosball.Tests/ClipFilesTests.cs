using PitchWise.Foosball.Host;

namespace PitchWise.Foosball.Tests;

public sealed class ClipFilesTests : IDisposable
{
    private const string Match = "2026-12-29_20-00-00";
    private readonly string _root = Directory.CreateTempSubdirectory("foosball-clips-").FullName;
    private readonly string _matches;

    public ClipFilesTests()
    {
        _matches = Path.Combine(_root, "matches");
        foreach (var folder in new[] { Path.Combine(_matches, Match), Path.Combine(_matches, "other"), _root })
        {
            Directory.CreateDirectory(Path.Combine(folder, "clips"));
            File.WriteAllText(Path.Combine(folder, "clips", "goal-01.mp4"), "");
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void FindsTheClipOfAGoal() =>
        Assert.Equal(Path.Combine(_matches, Match, "clips", "goal-01.mp4"), ClipFiles.Find(_matches, Match, 1));

    [Theory]
    [InlineData(Match, 2)] // no such goal
    [InlineData(Match, 0)]
    [InlineData(Match, -1)]
    [InlineData("2026-12-29_20-00-01", 1)] // no such match
    [InlineData("other", 1)] // there, but not a match
    [InlineData("..", 1)]
    [InlineData(".", 1)]
    [InlineData("", 1)]
    [InlineData("../matches/" + Match, 1)]
    [InlineData(Match + "/../" + Match, 1)]
    [InlineData(" " + Match, 1)]
    public void FindsNothingElse(string match, int goal) => Assert.Null(ClipFiles.Find(_matches, match, goal));
}
