using PitchWise.Engine;
using PitchWise.Foosball.Vision.Tracking;

namespace PitchWise.Foosball.Tests;

/// <summary>A match counted frame by frame through the real engine with the repo's configs.</summary>
public sealed class FoosballMatchTests : IDisposable
{
    private const double Fps = 240;
    private const int KickFrame = 96;

    private static readonly string Rules = Path.Combine(AppContext.BaseDirectory, "rules.json");

    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-match-").FullName;
    private readonly TableModel _table = TableModel.Load(Path.Combine(AppContext.BaseDirectory, "table.json"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void AGoalIsReportedOnceWhileTheMatchRuns()
    {
        var match = NewMatch();
        var goals = new List<(int Frame, GoalEntry Goal)>();
        var shots = new List<ShotEntry>();
        var frames = KickIntoTheGoal();

        foreach (var frame in frames)
        {
            var before = match.Score;
            var update = match.Add(frame);
            shots.AddRange(update.Shots);
            goals.AddRange(update.Goals.Select(g => (frame.FrameIndex, g)));
            Assert.Equal(before.Left + update.Goals.Count, match.Score.Left);
        }

        var (at, goal) = Assert.Single(goals);
        var shot = Assert.Single(shots);
        Assert.Equal((TableSide.Left, (RodRole?)RodRole.Attack, (double?)shot.Kmh), (goal.Side, goal.Rod, goal.ShotKmh));
        var hold = GoalOptions.Load(Rules).HoldSeconds;
        Assert.InRange(at / Fps, goal.Seconds + hold - 1 / Fps, goal.Seconds + hold + 2 / Fps);
        Assert.True(at < frames[^1].FrameIndex); // during the match, not at its end
        Assert.Equal(new Score(1, 0), match.Score);

        var end = match.Finish();
        Assert.Empty(end.Shots);
        Assert.Empty(end.Goals);
    }

    [Fact]
    public void FinishJudgesTheShotInProgressOnce()
    {
        var match = NewMatch();
        // Stops while the ball is still on its way to the goal line.
        foreach (var frame in KickIntoTheGoal().Take(KickFrame + 15))
            Assert.Empty(match.Add(frame).Shots);

        Assert.Single(match.Finish().Shots);

        Assert.Empty(match.Finish().Shots);
        Assert.Single(match.Result(Fps, 1).Shots);
        Assert.Throws<InvalidOperationException>(() => match.Add(KickIntoTheGoal()[0]));
    }

    [Fact]
    public void AResultTakenDuringTheMatchStaysAsItWas()
    {
        var match = NewMatch();
        var frames = KickIntoTheGoal();
        foreach (var frame in frames.Take(KickFrame)) match.Add(frame);
        var early = match.Result(Fps, 1);

        foreach (var frame in frames.Skip(KickFrame)) match.Add(frame);

        Assert.Equal((0, 0, new Score(0, 0)), (early.Shots.Count, early.Goals.Count, early.Score));
        Assert.Equal(KickFrame / Fps, early.DurationSeconds, 9);
        Assert.Equal((1, 1), (match.Result(Fps, 1).Shots.Count, match.Result(Fps, 1).Goals.Count));
    }

    [Fact]
    public void TheWorldStateFileGivesTheSameResultWithItsFpsAndStride()
    {
        var path = Path.Combine(_dir, AnalysisFolder.WorldStateFile);
        var match = NewMatch();
        using (var dump = new WorldStateJsonl(new StreamWriter(path),
                   new WorldStateJsonl.Header(2 * Fps, 2, _table.Length, _table.Width, NormalizedCoords: false), ownsWriter: true))
            foreach (var frame in KickIntoTheGoal())
                dump.Append(frame);
        foreach (var frame in WorldStateReplay.ReadObservations(path)) match.Add(frame);
        match.Finish();

        var replayed = FoosballResult.FromWorldState(path, Engine, _table, ShotOptions.Load(Rules), GoalOptions.Load(Rules),
            HeatmapOptions.Load(Rules), Speed);

        Assert.Equal((2 * Fps, 2), (replayed.Fps, replayed.Stride));
        Assert.Equal(Json(match.Result(2 * Fps, 2)), Json(replayed));
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{"f":0,"t":0,"n":false,"ball":null,"p":[]}""")]
    public void AFileWithoutAHeaderIsRejected(string content)
    {
        var path = Path.Combine(_dir, "broken.jsonl");
        File.WriteAllText(path, content);

        Assert.Throws<InvalidDataException>(() => FoosballResult.FromWorldState(path, Engine, _table,
            ShotOptions.Load(Rules), GoalOptions.Load(Rules), HeatmapOptions.Load(Rules), Speed));
    }

    private EngineConfig Engine => FoosballEngineConfig.Load(Path.Combine(AppContext.BaseDirectory, "engine.json"), _table);

    private static BallSpeedOptions Speed => TrackerOptions.Load(Path.Combine(AppContext.BaseDirectory, "tracker.json")).Speed;

    private FoosballMatch NewMatch() => new(Engine, _table, ShotOptions.Load(Rules), GoalOptions.Load(Rules),
        HeatmapOptions.Load(Rules), Speed);

    private string Json(FoosballResult result)
    {
        var path = Path.Combine(_dir, AnalysisFolder.ResultFile);
        result.Save(path);
        return File.ReadAllText(path);
    }

    /// <summary>A ball at rest at the Left attack, kicked at 2 m/s into the Right goal, then 0.8 s in its pocket.</summary>
    private List<FrameObservation> KickIntoTheGoal()
    {
        var frames = new List<FrameObservation>();
        var x = _table.Rods.Single(r => r is { Owner: TableSide.Left, Role: RodRole.Attack }).X + 0.02;
        for (var frame = 0; frame < KickFrame + 220; frame++)
        {
            if (frame >= KickFrame) x = Math.Min(x + 2.0 / Fps, _table.Length + 0.02);
            frames.Add(new FrameObservation(frame, frame / Fps, Figures(), new BallObservation(x, _table.Width / 2, 0.9, true),
                NormalizedCoords: false));
        }
        return frames;
    }

    private List<PlayerObservation> Figures() =>
        [.. _table.Rods.SelectMany((rod, r) => Enumerable.Range(0, rod.FigureCount).Select(f =>
            new PlayerObservation(FigureIdentity.Id(r, f), FigureIdentity.RoleOf(rod.Role), FigureIdentity.TeamOf(rod.Owner),
                rod.X, _table.Width / 2 + (f - (rod.FigureCount - 1) / 2.0) * rod.FigureSpacing, 1)))];
}
