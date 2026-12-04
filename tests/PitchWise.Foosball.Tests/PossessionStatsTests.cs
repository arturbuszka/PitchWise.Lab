using PitchWise.Engine;
using PitchWise.Foosball.Vision.Tracking;

namespace PitchWise.Foosball.Tests;

public sealed class PossessionStatsTests : IDisposable
{
    private const double Fps = 240;

    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-possession-").FullName;
    private readonly TableModel _table = TableModel.Load(Path.Combine(AppContext.BaseDirectory, "table.json"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void SumsFramesPerSideAndRodAndLeavesLostTimeOut()
    {
        var stats = new PossessionStats(_table);
        // rod 0 is the Left goalkeeper, rod 1 the Right attack (configs/foosball/table.json)
        Feed(stats, 240, Owned(FigureIdentity.Id(0, 1), TeamId.A));
        Feed(stats, 120, Owned(FigureIdentity.Id(1, 2), TeamId.B));
        Feed(stats, 60, new FootballContext(PossessionState.Contested, null, TeamId.Unknown, 0));
        Feed(stats, 60, FootballContext.Empty);
        Feed(stats, 100, FootballContext.Empty, ballConfidence: 0); // lost: in no share

        var report = stats.Report(1 / Fps);

        Assert.Equal(2.0, report.BallVisibleSeconds, 9);
        Assert.Equal(new PossessionShare(1.0, 0.5), Round(report.Left));
        Assert.Equal(new PossessionShare(0.5, 0.25), Round(report.Right));
        Assert.Equal(new PossessionShare(0.25, 0.125), Round(report.Contested));
        Assert.Equal(new PossessionShare(0.25, 0.125), Round(report.Loose));
        Assert.Equal(_table.Rods.Count, report.Rods.Count);
        Assert.Equal((TableSide.Left, RodRole.Goalkeeper, 1.0), (report.Rods[0].Owner, report.Rods[0].Role, Math.Round(report.Rods[0].Seconds, 9)));
        Assert.Equal((TableSide.Right, RodRole.Attack, 0.5), (report.Rods[1].Owner, report.Rods[1].Role, Math.Round(report.Rods[1].Seconds, 9)));
        Assert.All(report.Rods.Skip(2), rod => Assert.Equal(0, rod.Seconds));
        Assert.Equal((1, 1), (report.RodChanges, report.SideChanges));
    }

    [Fact]
    public void ChangesSkipLooseTimeAndCountOnlyOtherRods()
    {
        var stats = new PossessionStats(_table);
        Feed(stats, 10, Owned(FigureIdentity.Id(0, 0), TeamId.A));
        Feed(stats, 10, Owned(FigureIdentity.Id(0, 2), TeamId.A)); // other figure, same rod: no change
        Feed(stats, 10, FootballContext.Empty);
        Feed(stats, 10, Owned(FigureIdentity.Id(0, 1), TeamId.A)); // back to the same rod after loose: no change
        Feed(stats, 10, Owned(FigureIdentity.Id(2, 1), TeamId.A)); // Left midfield: a change, same player
        Feed(stats, 10, Owned(FigureIdentity.Id(3, 1), TeamId.B)); // Right midfield: a change of player

        var report = stats.Report(1 / Fps);

        Assert.Equal((2, 1), (report.RodChanges, report.SideChanges));
    }

    [Fact]
    public void EmptyMatchHasZeroSharesNotNaN()
    {
        var report = new PossessionStats(_table).Report(1 / Fps);

        Assert.Equal(new PossessionShare(0, 0), report.Left);
    }

    /// <summary>
    /// Through the real engine with the repo's engine.json: a ball resting 3 cm in front of a figure,
    /// with the next rod's figure twice as far, belongs to that figure's player.
    /// </summary>
    [Fact]
    public void BallInFrontOfAFigureBelongsToItsPlayerWithTheRepoThresholds()
    {
        var path = Path.Combine(_dir, AnalysisFolder.WorldStateFile);
        using (var dump = new WorldStateJsonl(new StreamWriter(path),
                   new WorldStateJsonl.Header(Fps, 1, _table.Length, _table.Width, NormalizedCoords: false), ownsWriter: true))
        {
            var middle = _table.Width / 2;
            var frame = 0;
            // one second at the Left goalkeeper, then one at the Right attack, both on the middle figure's line
            foreach (var rod in new[] { _table.Rods[0], _table.Rods[1] })
                for (var i = 0; i < Fps; i++, frame++)
                    dump.Append(new FrameObservation(frame, frame / Fps, Figures(), new BallObservation(rod.X + 0.03, middle, 0.9, true),
                        NormalizedCoords: false));
        }
        var engine = FoosballEngineConfig.Load(Path.Combine(AppContext.BaseDirectory, "engine.json"), _table);

        var result = FoosballResult.FromWorldState(path, engine, _table, RepoShots, RepoGoals, RepoHeatmap, RepoSpeed);

        var p = result.Possession;
        Assert.Equal(2.0, result.DurationSeconds, 9);
        Assert.Equal(2.0, p.BallVisibleSeconds, 9);
        // only the capture dwell at the start and at the handover is not owned
        Assert.InRange(p.Left.Seconds, 1 - 2 * engine.CaptureDwell, 1 + engine.CaptureDwell);
        Assert.InRange(p.Right.Seconds, 1 - 2 * engine.CaptureDwell, 1);
        Assert.Equal(0, p.Contested.Seconds);
        Assert.True(p.Rods[0].Seconds > 0.9 && p.Rods[1].Seconds > 0.9);
        Assert.Equal(1.0, p.Left.Share + p.Right.Share + p.Loose.Share + p.Contested.Share, 9);
    }

    [Fact]
    public void ResultIsSnakeCaseAndReadsBack()
    {
        var stats = new PossessionStats(_table);
        Feed(stats, 10, Owned(FigureIdentity.Id(0, 0), TeamId.A));
        var shots = new List<ShotEntry> { new(1.0, 1.02, 7.5, TableSide.Left, RodRole.Attack, 1, ShotOutcome.OnTarget) };
        var result = new FoosballResult(FoosballResult.CurrentSchemaVersion, Fps, 1, 10 / Fps, stats.Report(1 / Fps),
            shots, new PlayerShots(1, 1, 7.5), new PlayerShots(0, 0, null),
            [new GoalEntry(1.1, TableSide.Left, RodRole.Attack, 1, 7.5), new GoalEntry(3.0, TableSide.Right, null, null, null)],
            new Score(1, 1),
            new HeatmapReport(0.3, 2, 1, [[1.5, 0.5]], 2.0, 0.75, 0.25),
            new Players(new PlayerSummary(1, 1, 1, 7.5, 1.0, 0.5, 0.75), new PlayerSummary(1, 0, 0, null, 0.5, 0.25, 0.25)));
        var path = Path.Combine(_dir, AnalysisFolder.ResultFile);

        result.Save(path);

        var json = File.ReadAllText(path);
        Assert.Contains("\"schema_version\": 1", json);
        Assert.Contains("\"ball_visible_seconds\"", json);
        Assert.Contains("\"owner\": \"left\"", json);
        var back = FoosballResult.Load(path);
        Assert.Equal(result.Possession.Left, back.Possession.Left);
        Assert.Equal(result.Possession.Rods, back.Possession.Rods);
        Assert.Contains("\"peak_seconds\"", json);
        Assert.Contains("\"rod\": \"attack\"", json);
        Assert.Contains("\"outcome\": \"on_target\"", json);
        Assert.Equal(shots, back.Shots);
        Assert.Equal((result.ShotsLeft, result.ShotsRight), (back.ShotsLeft, back.ShotsRight));
        Assert.Contains("\"shot_kmh\"", json);
        Assert.Contains("\"rod\": null", json);
        Assert.Equal(result.Goals, back.Goals);
        Assert.Equal(new Score(1, 1), back.Score);
        Assert.Contains("\"left_half\": 0.75", json);
        Assert.Equal(result.Heatmap.Seconds, back.Heatmap.Seconds);
        Assert.Contains("\"half_share\"", json);
        Assert.Equal(result.Players, back.Players);
        Assert.Equal(result.Heatmap with { Seconds = [] }, back.Heatmap with { Seconds = [] });
    }

    /// <summary>
    /// Through the real engine with the repo's configs: a ball at rest in front of the Left attack's middle
    /// figure, kicked at 1.5 m/s toward the Right goal.
    /// </summary>
    [Fact]
    public void KickThroughTheRealEngineIsAShotInTheResult()
    {
        var path = Path.Combine(_dir, AnalysisFolder.WorldStateFile);
        var attack = _table.Rods.Select((rod, i) => (rod, i)).Single(r => r.rod is { Owner: TableSide.Left, Role: RodRole.Attack });
        using (var dump = new WorldStateJsonl(new StreamWriter(path),
                   new WorldStateJsonl.Header(Fps, 1, _table.Length, _table.Width, NormalizedCoords: false), ownsWriter: true))
        {
            var x = attack.rod.X + 0.02;
            for (var frame = 0; frame < 120; frame++)
            {
                if (frame >= 96) x += 1.5 / Fps; // the last 0.1 s
                dump.Append(new FrameObservation(frame, frame / Fps, Figures(), new BallObservation(x, _table.Width / 2, 0.9, true),
                    NormalizedCoords: false));
            }
        }
        var engine = FoosballEngineConfig.Load(Path.Combine(AppContext.BaseDirectory, "engine.json"), _table);

        var result = FoosballResult.FromWorldState(path, engine, _table, RepoShots, RepoGoals, RepoHeatmap, RepoSpeed);

        var shot = Assert.Single(result.Shots);
        Assert.Equal((TableSide.Left, RodRole.Attack, 1, ShotOutcome.OnTarget), (shot.Side, shot.Rod, shot.Figure, shot.Outcome));
        Assert.InRange(shot.Seconds, 95 / Fps, 100 / Fps);
        Assert.InRange(shot.Kmh, 4, 6); // 5.4 km/h, the filter and the smoothing still catching up
        Assert.Equal(new PlayerShots(1, 1, shot.Kmh), result.ShotsLeft);
        Assert.Equal(new PlayerShots(0, 0, null), result.ShotsRight);
    }

    /// <summary>The same kick, at 2 m/s, into the Right goal; the ball then lies in the goal's pocket for 0.5 s.</summary>
    [Fact]
    public void KickIntoThePocketIsAGoalWithItsAuthorInTheResult()
    {
        var path = Path.Combine(_dir, AnalysisFolder.WorldStateFile);
        var attack = _table.Rods.Single(r => r is { Owner: TableSide.Left, Role: RodRole.Attack });
        using (var dump = new WorldStateJsonl(new StreamWriter(path),
                   new WorldStateJsonl.Header(Fps, 1, _table.Length, _table.Width, NormalizedCoords: false), ownsWriter: true))
        {
            var x = attack.X + 0.02;
            for (var frame = 0; frame < 96 + 30 + 120; frame++)
            {
                if (frame >= 96) x = Math.Min(x + 2.0 / Fps, _table.Length + 0.02);
                dump.Append(new FrameObservation(frame, frame / Fps, Figures(), new BallObservation(x, _table.Width / 2, 0.9, true),
                    NormalizedCoords: false));
            }
        }
        var engine = FoosballEngineConfig.Load(Path.Combine(AppContext.BaseDirectory, "engine.json"), _table);

        var result = FoosballResult.FromWorldState(path, engine, _table, RepoShots, RepoGoals, RepoHeatmap, RepoSpeed);

        var shot = Assert.Single(result.Shots);
        var goal = Assert.Single(result.Goals);
        Assert.Equal((TableSide.Left, (RodRole?)RodRole.Attack, (int?)1, (double?)shot.Kmh),
            (goal.Side, goal.Rod, goal.Figure, goal.ShotKmh));
        Assert.InRange(goal.Seconds, shot.Seconds, shot.Seconds + 0.15); // 0.135 m to the line at 2 m/s
        Assert.Equal(new Score(1, 0), result.Score);
        // The players block gathers the sections above.
        var left = result.Players.Left;
        Assert.Equal((1, 1, 1, (double?)shot.Kmh), (left.Goals, left.Shots, left.OnTarget, left.FastestKmh));
        Assert.Equal((result.Possession.Left.Seconds, result.Possession.Left.Share, result.Heatmap.LeftHalf),
            (left.PossessionSeconds, left.PossessionShare, left.HalfShare));
        Assert.Equal((0, 0, result.Heatmap.RightHalf), (result.Players.Right.Goals, result.Players.Right.Shots, result.Players.Right.HalfShare));
    }

    private static HeatmapOptions RepoHeatmap => HeatmapOptions.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));

    private static GoalOptions RepoGoals => GoalOptions.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));

    private static ShotOptions RepoShots => ShotOptions.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));

    private static BallSpeedOptions RepoSpeed => TrackerOptions.Load(Path.Combine(AppContext.BaseDirectory, "tracker.json")).Speed;

    /// <summary>Every figure of every rod, spaced around the middle of the table's width.</summary>
    private List<PlayerObservation> Figures()
    {
        var players = new List<PlayerObservation>();
        for (var r = 0; r < _table.Rods.Count; r++)
        {
            var rod = _table.Rods[r];
            for (var f = 0; f < rod.FigureCount; f++)
                players.Add(new PlayerObservation(FigureIdentity.Id(r, f), FigureIdentity.RoleOf(rod.Role),
                    FigureIdentity.TeamOf(rod.Owner), rod.X, _table.Width / 2 + (f - (rod.FigureCount - 1) / 2.0) * rod.FigureSpacing, 1));
        }
        return players;
    }

    private static FootballContext Owned(int figure, TeamId team) =>
        new(team == TeamId.A ? PossessionState.TeamAControlled : PossessionState.TeamBControlled, figure, team, 0);

    private static void Feed(PossessionStats stats, int frames, FootballContext context, double ballConfidence = 0.9)
    {
        var ball = new BallState(0.1, 0.1, 0, 0, 0, false, ballConfidence);
        for (var i = 0; i < frames; i++)
            stats.Add(new WorldState(i, i / Fps, ball, [], context, Reliable: true));
    }

    private static PossessionShare Round(PossessionShare s) => new(Math.Round(s.Seconds, 9), Math.Round(s.Share, 9));
}
