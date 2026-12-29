using Microsoft.Extensions.Logging.Abstractions;
using PitchWise.Foosball.Host;

namespace PitchWise.Foosball.Tests;

public sealed class EveningRankingTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 30, 1, 30, 0); // past midnight, still the evening of the 29th
    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-evening-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("2026-12-30 01:30", "2026-12-29 06:00")]
    [InlineData("2026-12-30 05:59", "2026-12-29 06:00")]
    [InlineData("2026-12-30 06:00", "2026-12-30 06:00")]
    public void TheEveningRunsPastMidnight(string now, string start) =>
        Assert.Equal(DateTime.Parse(start), EveningRanking.EveningStart(DateTime.Parse(now), 6));

    [Fact]
    public void TakesTheFastestShotsOfTheEveningsMatches()
    {
        Save(new DateTime(2026, 12, 29, 5, 0, 0), 99); // the evening before
        Save(new DateTime(2026, 12, 29, 20, 0, 0), 10, 30);
        Save(new DateTime(2026, 12, 30, 0, 15, 0), 20, 5);

        var ranking = Load(size: 3);

        Assert.Equal(2, ranking.Matches);
        Assert.Equal([30, 20, 10], ranking.Fastest.Select(s => s.Kmh));
        Assert.Equal(new RankedShot(TableSide.Right, 30, new DateTime(2026, 12, 29, 20, 0, 1)), ranking.Fastest[0]); // 1 s into the match
    }

    [Fact]
    public void AMatchWithoutShotsCounts()
    {
        Save(new DateTime(2026, 12, 29, 20, 0, 0));

        Assert.Equal((1, 0), (Load().Matches, Load().Fastest.Count));
    }

    [Fact]
    public void LeavesOutWhatIsNoFinishedMatch()
    {
        Save(new DateTime(2026, 12, 29, 20, 0, 0), 10);
        Directory.CreateDirectory(Path.Combine(_dir, "2026-12-29_21-00-00")); // broken off
        Directory.CreateDirectory(Path.Combine(_dir, "copy of a match"));
        var broken = Directory.CreateDirectory(Path.Combine(_dir, "2026-12-29_22-00-00")).FullName;
        File.WriteAllText(Path.Combine(broken, AnalysisFolder.ResultFile), "{ \"schema_ver");

        Assert.Equal((1, 1), (Load().Matches, Load().Fastest.Count));
    }

    [Fact]
    public void WithoutAFolderThereIsNothingYet() =>
        Assert.Equal(EveningRanking.Empty, EveningRanking.Load(Path.Combine(_dir, "none"), Now, 6, 5, NullLogger.Instance));

    private EveningRanking Load(int size = 5) => EveningRanking.Load(_dir, Now, 6, size, NullLogger.Instance);

    /// <summary>A match with a shot every second.</summary>
    private void Save(DateTime started, params double[] kmh)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, EveningRanking.FolderName(started))).FullName;
        var shots = kmh.Select((k, i) => new ShotEntry(i, i + 0.1, k, i % 2 == 0 ? TableSide.Left : TableSide.Right,
            RodRole.Attack, 0, ShotOutcome.OnTarget)).ToList();
        // Only the shots matter here; the other sections may be missing.
        new FoosballResult(FoosballResult.CurrentSchemaVersion, 120, 1, 60, null!, shots, new(0, 0, null), new(0, 0, null), [],
            new Score(0, 0), null!, null!).Save(Path.Combine(folder, AnalysisFolder.ResultFile));
    }
}
