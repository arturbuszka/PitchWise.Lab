using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using PitchWise.Engine;

namespace PitchWise.Foosball;

/// <summary>When a burst of ball speed counts as a shot, read from the <c>shot</c> section of <c>rules.json</c>.</summary>
/// <param name="MinKmh">The smoothed speed a shot must reach; below it the rule re-arms.</param>
/// <param name="MinGainKmh">How much the speed must grow within <see cref="RiseSeconds"/>: a kick, not a ball rolling on.</param>
/// <param name="RiseSeconds">Window the gain is measured over.</param>
/// <param name="OwnerLookbackSeconds">How far before the rise the ball's owner may lie: possession lags a fast ball.</param>
/// <param name="MinTowardGoal">Share of the speed along the table toward the rival's goal, at the peak; 0.5 is within 60° of straight.</param>
/// <param name="PeakSeconds">After the start, how long the speed is followed for its peak.</param>
/// <param name="CooldownSeconds">The next shot needs the ball below <see cref="MinKmh"/> or this long after the last start.</param>
/// <param name="OutcomeSeconds">After the peak, how long the ball is followed to see where the shot went.</param>
/// <param name="GoalLineMargin">The ball's centre this far in front of the rival's goal line (metres) has crossed it. A ball
/// beside the goal stops at the end wall a ball's radius short of the line, so 0 tells the two apart.</param>
/// <param name="GoalMouthMargin">Beyond each goal post that still counts as on target, in metres.</param>
/// <param name="StopTowardKmh">Below this speed toward the rival's goal the ball has stopped going there: blocked, bounced or rolled out.</param>
/// <param name="StopSeconds">How long the ball must stay below <see cref="StopTowardKmh"/>: passing a figure dips the speed for a moment.</param>
/// <param name="BlockRodDistance">A ball stopping this close to a rod (along the table, metres) was stopped by it.</param>
/// <param name="CountFirstRodBlocks">Whether a ball that never got past the first rival rod in its way counts as a (blocked) shot.
/// A goalkeeper is the exception: a save is always a shot.</param>
public sealed record ShotOptions(
    [property: JsonRequired] double MinKmh,
    [property: JsonRequired] double MinGainKmh,
    [property: JsonRequired] double RiseSeconds,
    [property: JsonRequired] double OwnerLookbackSeconds,
    [property: JsonRequired] double MinTowardGoal,
    [property: JsonRequired] double PeakSeconds,
    [property: JsonRequired] double CooldownSeconds,
    [property: JsonRequired] double OutcomeSeconds,
    [property: JsonRequired] double GoalLineMargin,
    [property: JsonRequired] double GoalMouthMargin,
    [property: JsonRequired] double StopTowardKmh,
    [property: JsonRequired] double StopSeconds,
    [property: JsonRequired] double BlockRodDistance,
    [property: JsonRequired] bool CountFirstRodBlocks)
{
    private sealed record RulesFile([property: JsonRequired] ShotOptions Shot);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // A misspelt key would silently drop a threshold.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static ShotOptions Load(string path)
    {
        var options = (JsonSerializer.Deserialize<RulesFile>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Empty rules config {path}")).Shot;
        if (options.MinKmh <= 0 || options.MinGainKmh <= 0)
            throw new InvalidDataException($"{path}: shot speeds must be positive");
        if (options.RiseSeconds <= 0 || options.PeakSeconds <= 0 || options.OwnerLookbackSeconds < 0 || options.CooldownSeconds < 0)
            throw new InvalidDataException($"{path}: shot times must be positive");
        if (options.MinTowardGoal is < 0 or > 1)
            throw new InvalidDataException($"{path}: minTowardGoal must be within 0..1, got {options.MinTowardGoal}");
        if (options.OutcomeSeconds <= 0 || options.GoalMouthMargin < 0
            || options.StopTowardKmh < 0 || options.StopSeconds < 0 || options.BlockRodDistance < 0)
            throw new InvalidDataException($"{path}: shot outcome settings must not be negative");
        return options;
    }
}

public enum ShotOutcome
{
    /// <summary>Crossed the rival's goal line within the goal mouth. Seen from above, a ball flying over the goal does too.</summary>
    OnTarget,
    /// <summary>Stopped without a rival rod in the way, for one at the end wall beside the goal.</summary>
    Wide,
    /// <summary>Stopped at a rival rod past the first one, or at the goalkeeper: a save is here too.</summary>
    Blocked,
}

/// <param name="StartSeconds">Where the rise began: the kick.</param>
/// <param name="PeakSeconds">Time of the highest smoothed speed.</param>
/// <param name="FigureId">The figure that owned the ball before the kick, see <see cref="FigureIdentity"/>.</param>
public sealed record Shot(double StartSeconds, double PeakSeconds, double Kmh, int FigureId, int RodIndex, TableSide Side,
    ShotOutcome Outcome);

/// <summary>
/// A shot: the ball's speed jumps after a figure had it, and the ball heads for the rival's goal. Where it ends
/// up decides the outcome; a ball that stops at the shooter's own rod further up was a pass, not a shot, and
/// one stopped before it got past the first rival rod was not a shot either (unless configured otherwise).
/// Reads only <see cref="WorldState"/>; the speed is the same as on the overlay, from its own <see cref="BallSpeedMeter"/>.
/// </summary>
/// <remarks>
/// The direction is judged at the peak, not at the start: right after the kick the filter is still turning the
/// velocity from where the ball was going before.
/// </remarks>
public sealed class ShotRule(ShotOptions options, BallSpeedOptions speed, TableModel table) : IGameRule
{
    private const double KmhPerMetrePerSecond = 3.6;

    private sealed class Pending(double start, int figure, double deadline)
    {
        public double Start { get; } = start;
        public int Figure { get; } = figure;
        public TableSide Side { get; init; }
        /// <summary>End of the peak search, then, once the direction passed, end of the outcome search.</summary>
        public double Deadline { get; set; } = deadline;
        public bool Peaked { get; set; }
        public double PeakKmh { get; set; }
        public double PeakTime { get; set; }
        public BallState PeakBall { get; set; }
        public BallState LastSeen { get; set; }
        /// <summary>Where the ball first stopped going toward the goal, while it stays stopped.</summary>
        public (double Time, BallState Ball)? Stopped { get; set; }
    }

    private readonly BallSpeedMeter _meter = new(speed);
    private readonly Queue<(double Time, double Kmh)> _speeds = new();
    private readonly Queue<(double Time, int Figure)> _owners = new();
    private readonly List<Shot> _shots = [];
    private Pending? _pending;
    private bool _armed = true;
    private double _lastStart = double.NegativeInfinity;

    public string Name => GameEventType.Shot;

    public IReadOnlyList<Shot> Shots => _shots;

    public IEnumerable<GameEvent> OnFrame(WorldState state)
    {
        var t = state.TimestampSeconds;
        var kmh = _meter.Step(state.Ball, t);

        if (state.Context.PossessingPlayerId is int owner) _owners.Enqueue((t, owner));
        while (_owners.Count > 0 && _owners.Peek().Time < t - options.RiseSeconds - options.OwnerLookbackSeconds)
            _owners.Dequeue();

        if (_pending is { Peaked: false } pending)
        {
            if (kmh is double k && k > pending.PeakKmh)
                (pending.PeakKmh, pending.PeakTime, pending.PeakBall) = (k, t, state.Ball);
            pending.LastSeen = state.Ball.Confidence > 0 ? state.Ball : pending.LastSeen;
            // A lost ball ends the peak early: what came before is all there is.
            if (kmh is null || t >= pending.Deadline) return EndPeak(t);
            return [];
        }
        if (_pending is { } following)
            return Follow(following, state);

        if (kmh is not double now || !state.Reliable)
        {
            _speeds.Clear();
            return [];
        }

        if (!_armed && (now < options.MinKmh || t - _lastStart >= options.CooldownSeconds)) _armed = true;

        _speeds.Enqueue((t, now));
        while (_speeds.Peek().Time < t - options.RiseSeconds) _speeds.Dequeue();

        if (!_armed || now < options.MinKmh) return [];
        // The latest minimum: a ball at rest before the kick reads 0 for the whole window.
        var low = _speeds.Aggregate((a, b) => b.Kmh <= a.Kmh ? b : a);
        if (now - low.Kmh < options.MinGainKmh) return [];

        _armed = false;
        _lastStart = t;
        // Without an owner there is no author, and a ball nobody touched was not kicked.
        if (OwnerAt(low.Time) is int figure)
            _pending = new Pending(low.Time, figure, t + options.PeakSeconds)
            {
                Side = table.Rods[FigureIdentity.RodOf(figure)].Owner,
                PeakKmh = now, PeakTime = t, PeakBall = state.Ball, LastSeen = state.Ball,
            };
        return [];
    }

    public IEnumerable<GameEvent> Flush() =>
        _pending is not { } pending ? [] : pending.Peaked ? Finish(Judge(pending.Stopped?.Ball ?? pending.LastSeen, pending)) : EndPeak(double.PositiveInfinity, flush: true);

    /// <summary>The last owner at or before the rise, no further back than the lookback.</summary>
    private int? OwnerAt(double start)
    {
        int? found = null;
        foreach (var (time, figure) in _owners)
        {
            if (time > start) break;
            if (time >= start - options.OwnerLookbackSeconds) found = figure;
        }
        return found;
    }

    /// <summary>The direction is judged at the peak; a shot that passes is followed to see where it goes.</summary>
    private GameEvent[] EndPeak(double t, bool flush = false)
    {
        var pending = _pending!;
        var ball = pending.PeakBall;
        if (ball.Speed <= 0 || Toward(ball, pending.Side) / ball.Speed < options.MinTowardGoal)
        {
            Drop();
            return [];
        }
        if (flush) return Finish(Judge(pending.LastSeen, pending));
        pending.Peaked = true;
        pending.Deadline = t + options.OutcomeSeconds;
        return [];
    }

    private GameEvent[] Follow(Pending pending, WorldState state)
    {
        var ball = state.Ball;
        if (ball.Confidence <= 0) return Finish(Judge(pending.Stopped?.Ball ?? pending.LastSeen, pending));
        pending.LastSeen = ball;

        // Judged at the line, not before it: a slow ball may still turn in from the side, a fast one bounce off the wall.
        if (ToGoal(ball.X, pending.Side) <= options.GoalLineMargin)
            return Finish(Math.Abs(ball.Y - table.Width / 2) <= table.GoalWidth / 2 + options.GoalMouthMargin
                ? ShotOutcome.OnTarget : ShotOutcome.Wide);

        var t = state.TimestampSeconds;
        if (Toward(ball, pending.Side) * KmhPerMetrePerSecond >= options.StopTowardKmh) pending.Stopped = null;
        else pending.Stopped ??= (t, ball);
        // Where it stopped, not where it has rolled back to since.
        if (pending.Stopped is { } stop && t - stop.Time >= options.StopSeconds)
            return Finish(Judge(stop.Ball, pending));
        if (t >= pending.Deadline) return Finish(Judge(pending.Stopped?.Ball ?? ball, pending));
        return [];
    }

    /// <summary>Where a ball that did not reach the goal line stopped: at a rod, or nowhere in particular.</summary>
    /// <returns>Null when it was no shot: stopped at the shooter's own rod (a pass), or short of the first rival rod.</returns>
    private ShotOutcome? Judge(BallState ball, Pending pending)
    {
        var side = pending.Side;
        if (!options.CountFirstRodBlocks)
        {
            // The rival rod nearest in front of the shooter's own.
            var from = ToGoal(table.Rods[FigureIdentity.RodOf(pending.Figure)].X, side);
            var first = table.Rods.Where(r => r.Owner != side && ToGoal(r.X, side) < from).MaxBy(r => ToGoal(r.X, side));
            if (first is { Role: not RodRole.Goalkeeper }
                && ToGoal(ball.X, side) > ToGoal(first.X, side) - options.BlockRodDistance)
                return null;
        }
        var rod = table.Rods.MinBy(r => Math.Abs(r.X - ball.X))!;
        if (Math.Abs(rod.X - ball.X) > options.BlockRodDistance) return ShotOutcome.Wide;
        return rod.Owner == side ? null : ShotOutcome.Blocked;
    }

    /// <summary>Along-table velocity toward the rival's goal: Left (team A) shoots toward x = Length, Right toward x = 0.</summary>
    private static double Toward(BallState ball, TableSide side) => side == TableSide.Left ? ball.Vx : -ball.Vx;

    private double ToGoal(double x, TableSide side) => side == TableSide.Left ? table.Length - x : x;

    private void Drop()
    {
        _pending = null;
        _speeds.Clear();
    }

    private GameEvent[] Finish(ShotOutcome? outcome)
    {
        var pending = _pending!;
        Drop();
        if (outcome is not ShotOutcome result) return [];

        var rod = FigureIdentity.RodOf(pending.Figure);
        _shots.Add(new Shot(pending.Start, pending.PeakTime, pending.PeakKmh, pending.Figure, rod, pending.Side, result));
        return [new GameEvent(GameEventType.Shot, pending.Start, 1.0,
            string.Create(CultureInfo.InvariantCulture, $"{pending.PeakKmh:F1} km/h, {result}"),
            pending.Figure, FigureIdentity.TeamOf(pending.Side))];
    }
}
