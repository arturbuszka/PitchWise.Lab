using PitchWise.Engine;

namespace PitchWise.Foosball;

/// <param name="SmoothingSeconds">
/// Time constant of the smoothing. Longer steadies the number, but cuts the peak of a shot, which
/// crosses the table in a few tens of milliseconds.
/// </param>
/// <param name="MinKmh">Below this the ball counts as still: detector jitter on a resting ball reads as a small speed.</param>
/// <param name="GapSeconds">Unmeasured for longer than this, the filter's speed is a guess, so there is none.</param>
/// <param name="SettleSeconds">After such a gap, how long the ball must be measured without a break before its speed means something again.</param>
public sealed record BallSpeedOptions(double SmoothingSeconds, double MinKmh, double GapSeconds, double SettleSeconds);

/// <summary>
/// Ball speed in km/h for people: the engine filter's speed, smoothed over time. Stateful, feed frames in order.
/// </summary>
/// <remarks>
/// After a gap the filter's speed is not trusted: a ball the engine kept stuck to a figure while it really lay
/// elsewhere is pulled to the real one by the first accepted measurement, and the filter reads that jump as
/// speed (film 5: 36 km/h for a still ball, gone within 4 frames).
/// </remarks>
public sealed class BallSpeedMeter(BallSpeedOptions options)
{
    private const double KmhPerMetrePerSecond = 3.6;

    private double? _smoothed; // m/s
    private double _lastTime;
    private double? _lastMeasured;
    private double? _settledAt;

    /// <param name="timestamp">Seconds; the smoothing follows real time, so uneven frame spacing does not change it.</param>
    /// <returns>Km/h, 0 for a still ball, or null while the ball is lost or its speed unknown.</returns>
    public double? Step(BallState ball, double timestamp)
    {
        if (!Trusted(ball, timestamp))
        {
            // Speed from before the gap says nothing about the ball after it.
            _smoothed = null;
            return null;
        }

        if (_smoothed is not double previous)
            _smoothed = ball.Speed;
        else
        {
            var dt = timestamp - _lastTime;
            var alpha = options.SmoothingSeconds > 0 ? 1 - Math.Exp(-Math.Max(dt, 0) / options.SmoothingSeconds) : 1;
            _smoothed = previous + alpha * (ball.Speed - previous);
        }
        _lastTime = timestamp;

        var kmh = _smoothed.Value * KmhPerMetrePerSecond;
        return kmh < options.MinKmh ? 0 : kmh;
    }

    private bool Trusted(BallState ball, double timestamp)
    {
        if (ball.Confidence <= 0)
        {
            _lastMeasured = null;
            return false;
        }
        if (ball.Interpolated)
        {
            if (_settledAt is null)
                return _lastMeasured is double last && timestamp - last <= options.GapSeconds;
            // Settling needs measurements in a row: a lone detection after a gap (film 4: a false one in a
            // corner) leaves the filter as unsure as before.
            _settledAt = double.PositiveInfinity;
            return false;
        }

        // A measured frame: after a gap (or at the start, or an interrupted settling) the filter settles first.
        if (_lastMeasured is not double previous || timestamp - previous > options.GapSeconds
            || _settledAt is double.PositiveInfinity)
            _settledAt = timestamp + options.SettleSeconds;
        _lastMeasured = timestamp;
        if (_settledAt is double settled && timestamp < settled) return false;
        _settledAt = null;
        return true;
    }
}
