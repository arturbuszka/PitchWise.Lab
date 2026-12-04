using PitchWise.Engine;

namespace PitchWise.Foosball.Tests;

public sealed class ShotRuleTests : IDisposable
{
    private const double Fps = 240;

    private static readonly ShotOptions Options = new(MinKmh: 3, MinGainKmh: 2, RiseSeconds: 0.05,
        OwnerLookbackSeconds: 0.1, MinTowardGoal: 0.5, PeakSeconds: 0.05, CooldownSeconds: 0.3,
        OutcomeSeconds: 1.5, GoalLineMargin: 0, GoalMouthMargin: 0.01, StopTowardKmh: 1.0, StopSeconds: 0.1,
        BlockRodDistance: 0.03, CountFirstRodBlocks: false);
    private static readonly BallSpeedOptions Speed = new(SmoothingSeconds: 0.01, MinKmh: 1, GapSeconds: 0.05, SettleSeconds: 0.02);

    // configs/foosball/table.json, x from the Left goal: L goalkeeper 0.064, R attack 0.155, L midfield 0.247,
    // R midfield 0.338, L attack 0.430, R goalkeeper 0.521; goal 0.1 wide on a table 0.342 wide.
    private static readonly int LeftMidfield = FigureIdentity.Id(2, 1);
    private static readonly int RightMidfield = FigureIdentity.Id(3, 0);
    private static readonly int LeftAttack = FigureIdentity.Id(4, 1);
    private const double Middle = 0.171;

    private readonly TableModel _table = TableModel.Load(Path.Combine(AppContext.BaseDirectory, "table.json"));
    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-shot-").FullName;
    private int _frame;
    private double _x = 0.44, _y = Middle;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void KickIntoTheGoalMouthIsAShotOnTargetWithAuthorAndPeak()
    {
        var rule = new ShotRule(Options, Speed, _table);

        var events = Run(rule, (48, 0, 0, LeftAttack), (24, 2.0, 0.3, null));

        var shot = Assert.Single(rule.Shots);
        Assert.Equal((LeftAttack, 4, TableSide.Left, ShotOutcome.OnTarget), (shot.FigureId, shot.RodIndex, shot.Side, shot.Outcome));
        Assert.Equal(47 / Fps, shot.StartSeconds, 9); // the last frame at rest
        Assert.InRange(shot.Kmh, 7.0, 7.3);           // hypot(2.0, 0.3) m/s = 7.28 km/h, smoothed
        Assert.True(shot.PeakSeconds > shot.StartSeconds);
        var e = Assert.Single(events);
        Assert.Equal((GameEventType.Shot, LeftAttack, TeamId.A), (e.Type, e.PlayerId, e.Team));
        Assert.Equal(shot.StartSeconds, e.TimestampSeconds);
        Assert.EndsWith("km/h, OnTarget", e.Label);
    }

    [Fact]
    public void RightPlayerShootsTowardXZero()
    {
        var rule = new ShotRule(Options, Speed, _table);
        _x = 0.33;

        var events = Run(rule, (48, 0, 0, RightMidfield), (40, -2.0, 0, null)); // crosses x = 0

        Assert.Equal(TeamId.B, Assert.Single(events).Team);
        Assert.Equal((TableSide.Right, ShotOutcome.OnTarget), (rule.Shots[0].Side, rule.Shots[0].Outcome));
    }

    [Fact]
    public void StoppedAtTheEndWallBesideTheGoalIsWide()
    {
        var rule = new ShotRule(Options, Speed, _table);
        _y = 0.03;

        // 16 frames at 2 m/s end at x 0.573, a ball's radius short of the line
        Run(rule, (48, 0, 0, LeftAttack), (16, 2.0, 0, null), (48, 0, 0, null));

        Assert.Equal(ShotOutcome.Wide, Assert.Single(rule.Shots).Outcome);
    }

    [Fact]
    public void SoftShotTurningInFromTheSideIsOnTarget()
    {
        var rule = new ShotRule(Options, Speed, _table);
        _x = 0.16;
        _y = 0.06;

        // a Right attack shot across the table: beside the goal in front of the goalkeeper (y 0.095 at x 0.094),
        // inside the mouth at the line (y 0.145)
        Run(rule, (48, 0, 0, FigureIdentity.Id(1, 0)), (40, -1.5, 0.8, null));

        Assert.Equal(ShotOutcome.OnTarget, Assert.Single(rule.Shots).Outcome);
    }

    [Fact]
    public void StoppedAtARivalRodPastTheFirstIsBlocked()
    {
        var rule = new ShotRule(Options, Speed, _table);
        _x = 0.26;

        // past the Right midfield to the Right goalkeeper (x 0.518), which sends the ball back
        Run(rule, (48, 0, 0, LeftMidfield), (31, 2.0, 0, null), (48, -0.5, 0, null));

        Assert.Equal(ShotOutcome.Blocked, Assert.Single(rule.Shots).Outcome);
    }

    [Fact]
    public void BlockedAtTheFirstRivalRodIsNoShotUnlessConfigured()
    {
        // 9 frames at 2 m/s reach the Right midfield, the first rival rod, which sends the ball back
        var rule = new ShotRule(Options, Speed, _table);
        _x = 0.26;
        Assert.Empty(Run(rule, (48, 0, 0, LeftMidfield), (9, 2.0, 0, null), (48, -0.5, 0, null)));
        Assert.Empty(rule.Shots);

        rule = new ShotRule(Options with { CountFirstRodBlocks = true }, Speed, _table);
        _x = 0.26;
        Run(rule, (48, 0, 0, LeftMidfield), (9, 2.0, 0, null), (48, -0.5, 0, null));
        Assert.Equal(ShotOutcome.Blocked, Assert.Single(rule.Shots).Outcome);
    }

    [Fact]
    public void SaveByTheGoalkeeperRightInFrontIsAShot()
    {
        var rule = new ShotRule(Options, Speed, _table);

        // the Left attack's first rival rod is the goalkeeper (x 0.521)
        Run(rule, (48, 0, 0, LeftAttack), (9, 2.0, 0, null), (48, -0.5, 0, null));

        Assert.Equal(ShotOutcome.Blocked, Assert.Single(rule.Shots).Outcome);
    }

    [Fact]
    public void StoppedInOpenFieldIsWide()
    {
        var rule = new ShotRule(Options, Speed, _table);
        _x = 0.26;

        Run(rule, (48, 0, 0, LeftMidfield), (14, 2.0, 0, null), (48, 0, 0, null)); // stops at x 0.377, between rods

        Assert.Equal(ShotOutcome.Wide, Assert.Single(rule.Shots).Outcome);
    }

    [Fact]
    public void PassingAFigureForAMomentDoesNotEndTheShot()
    {
        // through the Right midfield, slowed for 4 frames at the own attack, then on into the goal
        var rule = new ShotRule(Options, Speed, _table);
        _x = 0.26;
        var kick = (_frame + 47) / Fps;
        Run(rule, (48, 0, 0, LeftMidfield), (19, 2.0, 0, null), (4, 0.1, 0, null), (30, 2.0, 0, null));
        var shot = Assert.Single(rule.Shots);
        Assert.Equal((kick, ShotOutcome.OnTarget), (shot.StartSeconds, shot.Outcome));

        // judged at once, the same dip reads as a pass to the own attack (what follows is a new kick)
        rule = new ShotRule(Options with { StopSeconds = 0 }, Speed, _table);
        _x = 0.26;
        kick = (_frame + 47) / Fps;
        Run(rule, (48, 0, 0, LeftMidfield), (19, 2.0, 0, null), (4, 0.1, 0, null), (30, 2.0, 0, null));
        Assert.DoesNotContain(rule.Shots, s => s.StartSeconds == kick);
    }

    [Fact]
    public void ForwardPassToTheOwnRodIsNotAShot()
    {
        var rule = new ShotRule(Options, Speed, _table);
        _x = 0.26;

        // through the Right midfield, stopped at the own attack (x 0.42)
        Assert.Empty(Run(rule, (48, 0, 0, LeftMidfield), (19, 2.0, 0, null), (48, 0, 0, LeftAttack)));
        Assert.Empty(rule.Shots);
    }

    [Fact]
    public void BackPassIsNotAShot()
    {
        var rule = new ShotRule(Options, Speed, _table);

        Assert.Empty(Run(rule, (48, 0, 0, LeftAttack), (24, -2.0, 0, null)));
        Assert.Empty(Run(rule, (48, 0, 0, LeftAttack), (24, 0.3, 2.0, null))); // across the table
        Assert.Empty(rule.Shots);
    }

    [Fact]
    public void SlowRollIsNotAShot()
    {
        var rule = new ShotRule(Options, Speed, _table);

        Assert.Empty(Run(rule, (48, 0, 0, LeftAttack), (240, 0.6, 0, LeftAttack))); // 2.2 km/h, below minKmh
        for (var i = 0; i <= 240; i++) // speeding up to 7.2 km/h over a second: no 2 km/h within 50 ms
            Assert.Empty(Run(rule, (1, 0.6 + 1.4 * i / 240.0, 0, LeftAttack)));
    }

    [Fact]
    public void WavySpeedWithinCooldownCountsOnceAndStoppingReArms()
    {
        var rule = new ShotRule(Options, Speed, _table);

        var events = Run(rule, (48, 0, 0, LeftAttack),
            (12, 2.0, 0, null), (12, 1.3, 0, null), (12, 2.0, 0, null), (12, 1.3, 0, null), (12, 2.0, 0, null)); // 0.25 s
        Assert.Single(events);

        _x = 0.44;
        events = Run(rule, (24, 0, 0, LeftAttack), (24, 2.0, 0, null));
        Assert.Single(events);
        Assert.Equal(2, rule.Shots.Count);
    }

    [Fact]
    public void WithoutAnOwnerThereIsNoShot()
    {
        var rule = new ShotRule(Options, Speed, _table);

        Assert.Empty(Run(rule, (48, 0, 0, null), (24, 2.0, 0, null)));
        _x = 0.44;
        Assert.Empty(Run(rule, (24, 0, 0, LeftAttack), (48, 0, 0, null), (24, 2.0, 0, null))); // owner 0.2 s back, past the lookback
    }

    [Fact]
    public void FlushEmitsAShotStillWaitingForItsPeak()
    {
        var rule = new ShotRule(Options, Speed, _table);

        Assert.Empty(Run(rule, (48, 0, 0, LeftAttack), (4, 2.0, 0, null)));

        Assert.Single(rule.Flush());
        Assert.Single(rule.Shots);
    }

    [Fact]
    public void RepoRulesLoadAndATypoIsRejected()
    {
        var options = ShotOptions.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));
        Assert.True(options.MinKmh > 0);

        var path = Path.Combine(_dir, "rules.json");
        File.WriteAllText(path, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rules.json"))
            .Replace("\"minKmh\"", "\"minKmhh\""));
        Assert.ThrowsAny<Exception>(() => ShotOptions.Load(path));
    }

    /// <summary>
    /// Feeds runs of frames at a constant ball velocity (m/s), owned by a figure or loose; the ball moves on from
    /// where the last run left it. Returns the events.
    /// </summary>
    private List<GameEvent> Run(ShotRule rule, params (int Frames, double Vx, double Vy, int? Owner)[] runs)
    {
        var events = new List<GameEvent>();
        foreach (var (frames, vx, vy, owner) in runs)
            for (var i = 0; i < frames; i++, _frame++)
            {
                _x += vx / Fps;
                _y += vy / Fps;
                var ball = new BallState(_x, _y, vx, vy, Math.Sqrt(vx * vx + vy * vy), false, 0.9);
                var context = owner is int id
                    ? new FootballContext(PossessionState.TeamAControlled, id, TeamId.A, 0)
                    : FootballContext.Empty;
                events.AddRange(rule.OnFrame(new WorldState(_frame, _frame / Fps, ball, [], context, true)));
            }
        return events;
    }
}
