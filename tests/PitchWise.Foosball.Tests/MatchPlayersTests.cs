namespace PitchWise.Foosball.Tests;

public sealed class MatchPlayersTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-players-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("Żółć", "Olek 2")]
    [InlineData("Ala", null)]
    [InlineData(null, null)]
    public void ReadsBackWhatItSaved(string? left, string? right)
    {
        new MatchPlayers(left, right).Save(_dir);

        Assert.Equal(new MatchPlayers(left, right), MatchPlayers.Load(_dir));
    }

    [Fact]
    public void AFolderWithoutTheFileHasNoNicks() => Assert.Equal(MatchPlayers.None, MatchPlayers.Load(_dir));

    [Fact]
    public void AResultFromBeforeTheNicksStillLoads()
    {
        var path = Path.Combine(_dir, AnalysisFolder.ResultFile);
        const string Summary = """{ "goals": 3, "shots": 4, "on_target": 3, "fastest_kmh": 12.5, "possession_seconds": 9, "possession_share": 0.5, "half_share": 0.5 }""";
        File.WriteAllText(path, $$"""{ "schema_version": 1, "fps": 120, "stride": 1, "duration_seconds": 60, "players": { "left": {{Summary}}, "right": {{Summary}} } }""");

        var old = FoosballResult.Load(path);
        Assert.Equal((3, null), (old.Players.Left.Goals, old.Players.Left.Nick));

        old.WithPlayers(new MatchPlayers("Ala", null)).Save(path);
        var named = FoosballResult.Load(path).Players;
        Assert.Equal(old.Players.Left with { Nick = "Ala" }, named.Left);
        Assert.Equal(old.Players.Right, named.Right);
    }
}
