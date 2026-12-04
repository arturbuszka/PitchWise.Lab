using PitchWise.Engine;

namespace PitchWise.Foosball.Tests;

public sealed class BallHeatmapTests : IDisposable
{
    private const double Fps = 240;

    // configs/foosball/table.json: 0.585 × 0.342; with 0.015 m cells 39 × 23 (the last row sticks out 3 mm).
    private readonly TableModel _table = TableModel.Load(Path.Combine(AppContext.BaseDirectory, "table.json"));
    private readonly BallHeatmap _map;
    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-heatmap-").FullName;
    private int _frame;

    public BallHeatmapTests() => _map = new BallHeatmap(new HeatmapOptions(0.015, 1000), _table);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void BallAtRestPutsAllItsTimeInOneCell()
    {
        Feed(240, 0.100, 0.050); // column 6, row 3

        var report = _map.Report(1 / Fps);

        Assert.Equal((39, 23), (report.Columns, report.Rows));
        Assert.Equal(23, report.Seconds.Length);
        Assert.All(report.Seconds, row => Assert.Equal(39, row.Length));
        Assert.Equal(1.0, report.Seconds[3][6], 9);
        Assert.Equal(1.0, report.Seconds.Sum(row => row.Sum()), 9);
        Assert.Equal((1.0, 1.0, 0.0), (report.MeasuredSeconds, report.LeftHalf, report.RightHalf));
    }

    [Fact]
    public void PredictedLostAndOffFieldBallIsNotInTheMap()
    {
        Feed(120, 0.400, 0.171);
        Feed(60, 0.400, 0.171, interpolated: true);
        Feed(60, 0.400, 0.171, confidence: 0);
        Feed(60, _table.Length + 0.02, 0.171); // in the goal's pocket after a goal

        var report = _map.Report(1 / Fps);

        Assert.Equal(0.5, report.MeasuredSeconds, 9);
        Assert.Equal(0.5, report.Seconds.Sum(row => row.Sum()), 9);
        Assert.Equal((0.0, 1.0), (report.LeftHalf, report.RightHalf));
    }

    [Fact]
    public void BallOnTheFarEdgeIsInTheLastCellAndHalvesAddUp()
    {
        Feed(60, _table.Length, _table.Width);
        Feed(180, 0.010, 0.010);

        var report = _map.Report(1 / Fps);

        Assert.Equal(0.25, report.Seconds[22][38], 9);
        Assert.Equal(0.75, report.Seconds[0][0], 9);
        Assert.Equal((0.75, 0.25), (report.LeftHalf, report.RightHalf));
    }

    [Fact]
    public void RepoRulesLoadAndATypoIsRejected()
    {
        var repo = Path.Combine(AppContext.BaseDirectory, "rules.json");
        Assert.True(HeatmapOptions.Load(repo).CellSize > 0);

        var path = Path.Combine(_dir, "rules.json");
        File.WriteAllText(path, File.ReadAllText(repo).Replace("\"cellSize\"", "\"cellsize_\""));
        Assert.ThrowsAny<Exception>(() => HeatmapOptions.Load(path));
        Assert.ThrowsAny<Exception>(() => ShotOptions.Load(path));
    }

    private void Feed(int frames, double x, double y, bool interpolated = false, double confidence = 0.9)
    {
        for (var i = 0; i < frames; i++, _frame++)
            _map.Add(new WorldState(_frame, _frame / Fps, new BallState(x, y, 0, 0, 0, interpolated, confidence), [],
                FootballContext.Empty, true));
    }
}
