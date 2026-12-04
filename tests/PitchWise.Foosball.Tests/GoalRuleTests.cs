using PitchWise.Engine;

namespace PitchWise.Foosball.Tests;

public sealed class GoalRuleTests : IDisposable
{
    private const double Fps = 240;

    private static readonly ShotOptions Shots = new(MinKmh: 3, MinGainKmh: 2, RiseSeconds: 0.05,
        OwnerLookbackSeconds: 0.1, MinTowardGoal: 0.5, PeakSeconds: 0.05, CooldownSeconds: 0.3,
        OutcomeSeconds: 1.5, GoalLineMargin: 0, GoalMouthMargin: 0.01, StopTowardKmh: 1.0, StopSeconds: 0.1,
        BlockRodDistance: 0.03, CountFirstRodBlocks: false);
    private static readonly GoalOptions Options = new(GoalLineMargin: 0, GoalMouthMargin: 0.01, HoldSeconds: 0.3,
        ReturnDistance: 0.02, RearmDistance: 0.1, ScorerSeconds: 1.5);
    private static readonly BallSpeedOptions Speed = new(SmoothingSeconds: 0.01, MinKmh: 1, GapSeconds: 0.05, SettleSeconds: 0.02);

    // configs/foosball/table.json: 0.585 × 0.342, goal 0.1 wide, L attack at x = 0.430.
    private static readonly int LeftAttack = FigureIdentity.Id(4, 1);
    private const double Middle = 0.171;

    private readonly TableModel _table = TableModel.Load(Path.Combine(AppContext.BaseDirectory, "table.json"));
    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-goal-").FullName;
    private readonly ShotRule _shots;
    private readonly GoalRule _rule;
    private int _frame;
    private double _x = 0.44, _y = Middle;

    public GoalRuleTests()
    {
        _shots = new ShotRule(Shots, Speed, _table);
        _rule = new GoalRule(Options, _shots, _table);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // The L attack kicks at 2 m/s: the ball crosses the line at x = 0.585 on its 18th frame and stops 22 mm behind it.
    private (int, double, double, int?)[] Kick => [(48, 0, 0, LeftAttack), (20, 2.0, 0, null)];
    private const double Crossing = (48 + 17) / Fps;

    [Fact]
    public void BallHeldInThePocketIsAGoalOfTheShooterWithAuthor()
    {
        var events = Run([.. Kick, (100, 0, 0, null)]);

        var goal = Assert.Single(_rule.Goals);
        Assert.Equal((TableSide.Left, LeftAttack, 4), (goal.Scorer, goal.FigureId, goal.RodIndex));
        Assert.Equal(Crossing, goal.Seconds, 9);
        Assert.Equal(Assert.Single(_shots.Shots).Kmh, goal.ShotKmh);
        var e = Assert.Single(events, e => e.Type == GameEventType.Goal);
        Assert.Equal((GameEventType.Goal, TeamId.A, (int?)LeftAttack), (e.Type, e.Team, e.PlayerId));
    }

    [Fact]
    public void ShortCrossingThatComesBackIsNoGoal()
    {
        Run([.. Kick, (10, 0, 0, null), (30, -2.0, 0, null), (100, 0, 0, null)]);

        Assert.Empty(_rule.Goals);
    }

    [Fact]
    public void CrossingBesideTheGoalMouthIsNoGoal()
    {
        _y = Middle + 0.1 / 2 + 0.02;

        Run([.. Kick, (100, 0, 0, null)]);

        Assert.Empty(_rule.Goals);
    }

    [Fact]
    public void BallLostBehindTheLineIsAGoal()
    {
        Run([(48, 0, 0, LeftAttack), (20, 2.0, 0, null)]);
        Lost(100);

        Assert.Equal(Crossing, Assert.Single(_rule.Goals).Seconds, 9);
    }

    [Fact]
    public void SameGoalCountsAgainOnlyAfterTheBallCameBackOntoTheTable()
    {
        Run([.. Kick, (300, 0, 0, null)]);
        Assert.Single(_rule.Goals);

        // Lifted out to 37 mm in front of the line (past returnDistance, short of rearmDistance) and back in.
        Run([(7, -2.0, 0, null), (20, 0, 0, null), (7, 2.0, 0, null), (100, 0, 0, null)]);
        Assert.Single(_rule.Goals);

        // Put back on the table and scored again.
        Run([(40, -2.0, 0, null), (20, 0, 0, null), (40, 2.0, 0, null), (100, 0, 0, null)]);
        Assert.Equal(2, _rule.Goals.Count);
    }

    [Fact]
    public void BallRollingInWithoutAShotIsAGoalWithoutAuthor()
    {
        // Slowly into the Right player's goal at x = 0, below any shot speed.
        _x = 0.015;
        Run([(48, 0, 0, null), (40, -0.3, 0, null), (100, 0, 0, null)]);

        var goal = Assert.Single(_rule.Goals);
        Assert.Equal(TableSide.Right, goal.Scorer);
        Assert.Null(goal.FigureId);
        Assert.Null(goal.ShotKmh);
        Assert.Empty(_shots.Shots);
    }

    [Fact]
    public void RepoRulesLoadAndATypoIsRejected()
    {
        var repo = Path.Combine(AppContext.BaseDirectory, "rules.json");
        Assert.True(GoalOptions.Load(repo).HoldSeconds > 0);
        Assert.True(ShotOptions.Load(repo).MinKmh > 0); // the shot loader accepts the goal section

        var path = Path.Combine(_dir, "rules.json");
        File.WriteAllText(path, File.ReadAllText(repo).Replace("\"holdSeconds\"", "\"holdSecond\""));
        Assert.ThrowsAny<Exception>(() => GoalOptions.Load(path));
        Assert.ThrowsAny<Exception>(() => ShotOptions.Load(path));
    }

    /// <summary>Runs of frames at a constant ball velocity (m/s), owned or loose, through the shot rule and then the goal rule.</summary>
    private List<GameEvent> Run(params (int Frames, double Vx, double Vy, int? Owner)[] runs)
    {
        var events = new List<GameEvent>();
        foreach (var (frames, vx, vy, owner) in runs)
            for (var i = 0; i < frames; i++)
            {
                _x += vx / Fps;
                _y += vy / Fps;
                var context = owner is int id
                    ? new FootballContext(PossessionState.TeamAControlled, id, TeamId.A, 0)
                    : FootballContext.Empty;
                events.AddRange(Step(new BallState(_x, _y, vx, vy, Math.Sqrt(vx * vx + vy * vy), false, 0.9), context));
            }
        return events;
    }

    /// <summary>Frames with no ball measured, as when it drops into a deep goal.</summary>
    private void Lost(int frames)
    {
        for (var i = 0; i < frames; i++) Step(default, FootballContext.Empty);
    }

    private List<GameEvent> Step(BallState ball, FootballContext context)
    {
        var state = new WorldState(_frame, _frame / Fps, ball, [], context, true);
        _frame++;
        return [.. _shots.OnFrame(state), .. _rule.OnFrame(state)];
    }
}
