using PitchWise.Engine;

namespace PitchWise.Foosball;

/// <summary>What one frame added to the match; on nearly every frame nothing.</summary>
public sealed record MatchUpdate(IReadOnlyList<ShotEntry> Shots, IReadOnlyList<GoalEntry> Goals)
{
    public static MatchUpdate Empty { get; } = new([], []);
}

/// <summary>
/// One match, counted frame by frame: the engine, the shot and goal rules and the statistics. The same code
/// counts a live match and a recording's <c>world_state.jsonl</c> (<see cref="FoosballResult.FromWorldState"/>),
/// so both find the same shots and goals. The file rounds to 6 decimals, so a live km/h may differ in the 4th
/// decimal and a time by a frame. Not thread-safe: feed it from one thread, in frame order.
/// </summary>
public sealed class FoosballMatch
{
    private readonly TableModel _table;
    private readonly WorldStateBuilder _builder;
    private readonly ShotRule _shotRule;
    private readonly GoalRule _goalRule;
    private readonly RuleEngine _engine;
    private readonly PossessionStats _possession;
    private readonly BallHeatmap _heatmap;
    private readonly List<ShotEntry> _shots = [];
    private readonly List<GoalEntry> _goals = [];
    private int _frames;
    private bool _finished;

    /// <param name="speed">The ball speed settings of the analysis (<c>tracker.json</c>), so shots read the overlay's km/h.</param>
    public FoosballMatch(EngineConfig engine, TableModel table, ShotOptions shot, GoalOptions goal,
        HeatmapOptions heatmap, BallSpeedOptions speed)
    {
        _table = table;
        _builder = new WorldStateBuilder(engine);
        _shotRule = new ShotRule(shot, speed, table);
        _goalRule = new GoalRule(goal, _shotRule, table);
        // The shot rule first, so a goal finds the shot that crossed the line on the same frame.
        _engine = new RuleEngine([_shotRule, _goalRule], engine);
        _possession = new PossessionStats(table);
        _heatmap = new BallHeatmap(heatmap, table);
    }

    public Score Score { get; private set; } = new(0, 0);

    /// <returns>The shots and goals decided on this frame. They happened a little earlier: a goal, for one,
    /// is declared <see cref="GoalOptions.HoldSeconds"/> after the ball crossed the line.</returns>
    public MatchUpdate Add(FrameObservation observation)
    {
        if (_finished) throw new InvalidOperationException("The match is finished");
        var state = _builder.Add(observation);
        _frames++;
        _possession.Add(state);
        _heatmap.Add(state);
        _engine.OnFrame(state);
        return Collect();
    }

    /// <summary>Ends the match: a shot still being followed is judged by what was seen of it.</summary>
    public MatchUpdate Finish()
    {
        if (_finished) return MatchUpdate.Empty;
        _finished = true;
        _engine.Flush();
        return Collect();
    }

    /// <summary>The statistics so far; call <see cref="Finish"/> first for the final ones.</summary>
    /// <param name="fps">Frame rate of the source, before the stride.</param>
    /// <param name="stride">Every how many source frames one was added.</param>
    public FoosballResult Result(double fps, int stride)
    {
        var frameSeconds = stride / fps;
        var possession = _possession.Report(frameSeconds);
        var map = _heatmap.Report(frameSeconds);
        var (left, right) = (Totals(TableSide.Left), Totals(TableSide.Right));
        // Copies, so a result taken during the match does not change with it.
        return new FoosballResult(FoosballResult.CurrentSchemaVersion, fps, stride, _frames * frameSeconds,
            possession, [.. _shots], left, right, [.. _goals], Score, map,
            new Players(
                Summary(Score.Left, left, possession.Left, map.LeftHalf),
                Summary(Score.Right, right, possession.Right, map.RightHalf)));
    }

    /// <summary>Takes over what the rules added to their lists since the last call.</summary>
    /// <remarks>Not from the engine's events: <see cref="RuleEngine"/> may drop events within its own cooldown.</remarks>
    private MatchUpdate Collect()
    {
        var (shots, goals) = (_shotRule.Shots, _goalRule.Goals);
        if (shots.Count == _shots.Count && goals.Count == _goals.Count) return MatchUpdate.Empty;

        var newShots = shots.Skip(_shots.Count).Select(s => new ShotEntry(s.StartSeconds, s.PeakSeconds, s.Kmh, s.Side,
            _table.Rods[s.RodIndex].Role, FigureIdentity.FigureOf(s.FigureId), s.Outcome)).ToList();
        var newGoals = goals.Skip(_goals.Count).Select(g => new GoalEntry(g.Seconds, g.Scorer,
            g.RodIndex is int rod ? _table.Rods[rod].Role : null,
            g.FigureId is int figure ? FigureIdentity.FigureOf(figure) : null, g.ShotKmh)).ToList();
        _shots.AddRange(newShots);
        _goals.AddRange(newGoals);
        Score = new Score(_goals.Count(g => g.Side == TableSide.Left), _goals.Count(g => g.Side == TableSide.Right));
        return new MatchUpdate(newShots, newGoals);
    }

    private static PlayerSummary Summary(int goals, PlayerShots shots, PossessionShare possession, double half) =>
        new(goals, shots.Count, shots.OnTarget, shots.FastestKmh, possession.Seconds, possession.Share, half);

    private PlayerShots Totals(TableSide side)
    {
        var own = _shots.Where(s => s.Side == side).ToList();
        return new PlayerShots(own.Count, own.Count(s => s.Outcome == ShotOutcome.OnTarget), own.Count > 0 ? own.Max(s => s.Kmh) : null);
    }
}
