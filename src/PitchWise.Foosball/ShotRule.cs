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
public sealed record ShotOptions(
    [property: JsonRequired] double MinKmh,
    [property: JsonRequired] double MinGainKmh,
    [property: JsonRequired] double RiseSeconds,
    [property: JsonRequired] double OwnerLookbackSeconds,
    [property: JsonRequired] double MinTowardGoal,
    [property: JsonRequired] double PeakSeconds,
    [property: JsonRequired] double CooldownSeconds)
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
        return options;
    }
}

/// <param name="StartSeconds">Where the rise began: the kick.</param>
/// <param name="PeakSeconds">Time of the highest smoothed speed.</param>
/// <param name="FigureId">The figure that owned the ball before the kick, see <see cref="FigureIdentity"/>.</param>
public sealed record Shot(double StartSeconds, double PeakSeconds, double Kmh, int FigureId, int RodIndex, TableSide Side);

/// <summary>
/// A shot: the ball's speed jumps after a figure had it, and the ball heads for the rival's goal.
/// Reads only <see cref="WorldState"/>; the speed is the same as on the overlay, from its own <see cref="BallSpeedMeter"/>.
/// </summary>
/// <remarks>
/// The direction is judged at the peak, not at the start: right after the kick the filter is still turning the
/// velocity from where the ball was going before.
/// </remarks>
public sealed class ShotRule(ShotOptions options, BallSpeedOptions speed, TableModel table) : IGameRule
{
    private sealed class Pending(double start, int figure, double deadline)
    {
        public double Start { get; } = start;
        public int Figure { get; } = figure;
        public double Deadline { get; } = deadline;
        public double PeakKmh { get; set; }
        public double PeakTime { get; set; }
        public BallState PeakBall { get; set; }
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

        if (_pending is { } pending)
        {
            if (kmh is double k && k > pending.PeakKmh)
                (pending.PeakKmh, pending.PeakTime, pending.PeakBall) = (k, t, state.Ball);
            // A lost ball ends the peak early: what came before is all there is.
            if (kmh is null || t >= pending.Deadline) return Finish();
            return [];
        }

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
            _pending = new Pending(low.Time, figure, t + options.PeakSeconds) { PeakKmh = now, PeakTime = t, PeakBall = state.Ball };
        return [];
    }

    public IEnumerable<GameEvent> Flush() => _pending is null ? [] : Finish();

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

    private GameEvent[] Finish()
    {
        var pending = _pending!;
        _pending = null;
        _speeds.Clear();

        var rod = FigureIdentity.RodOf(pending.Figure);
        var side = table.Rods[rod].Owner;
        var ball = pending.PeakBall;
        // Left (team A) shoots toward x = Length, Right toward x = 0.
        var toward = side == TableSide.Left ? ball.Vx : -ball.Vx;
        if (ball.Speed <= 0 || toward / ball.Speed < options.MinTowardGoal) return [];

        _shots.Add(new Shot(pending.Start, pending.PeakTime, pending.PeakKmh, pending.Figure, rod, side));
        return [new GameEvent(GameEventType.Shot, pending.Start, 1.0,
            pending.PeakKmh.ToString("F1", CultureInfo.InvariantCulture) + " km/h",
            pending.Figure, FigureIdentity.TeamOf(side))];
    }
}
