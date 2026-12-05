using System.Text.Json.Serialization;

namespace PitchWise.Foosball.Vision.Frames;

/// <summary>When a camera counts as stable, the <c>stability</c> section of <c>camera.json</c>.</summary>
/// <param name="WarmupSeconds">Left out at the start: the first frame comes after a pause of ~1.5 s while the camera starts.</param>
/// <param name="MinSecondFps">Every whole second must have at least this many frames.</param>
/// <param name="MaxDroppedShare">Dropped frames as a share of all the camera should have given.</param>
/// <param name="GapPeriods">A gap longer than this many frame periods holds dropped frames; driver times jitter up to ~1.45.</param>
public sealed record FrameRateOptions(
    [property: JsonRequired] double WarmupSeconds,
    [property: JsonRequired] double MinSecondFps,
    [property: JsonRequired] double MaxDroppedShare,
    [property: JsonRequired] double GapPeriods);

/// <param name="Frames">Frames after the warm-up.</param>
/// <param name="Seconds">From the first to the last of them.</param>
/// <param name="MinSecondFps">Fewest frames in a whole second; null before the first second is complete.</param>
/// <param name="Dropped">Frames missing from gaps longer than <see cref="FrameRateOptions.GapPeriods"/>.</param>
/// <param name="MaxGapMs">Longest time between two frames.</param>
public sealed record FrameRateReport(
    long Frames, double Seconds, double MeanFps, int? MinSecondFps, long Dropped, double DroppedShare, double MaxGapMs, bool Stable);

/// <summary>
/// Measures how evenly a source gives frames, from their timestamps alone, so the same check works on a
/// camera (driver times) and in tests. Frames the driver dropped leave longer gaps, which it counts.
/// </summary>
public sealed class FrameRateMeter(double fps, FrameRateOptions options)
{
    private TimeSpan? _first, _last;
    private long _frames, _dropped;
    private double _maxGap;
    private long _second; // index of the whole second being filled, from the first measured frame
    private int _inSecond;
    private int? _minSecond;

    /// <summary>Adds the next frame; timestamps must rise.</summary>
    public void Add(TimeSpan timestamp)
    {
        if (timestamp.TotalSeconds < options.WarmupSeconds) return;
        if (_last is { } last)
        {
            var gap = (timestamp - last).TotalSeconds;
            _maxGap = Math.Max(_maxGap, gap);
            if (gap * fps > options.GapPeriods) _dropped += Math.Max(1, (long)Math.Round(gap * fps) - 1);
        }
        _first ??= timestamp;
        _last = timestamp;
        _frames++;

        var second = (long)(timestamp - _first.Value).TotalSeconds;
        for (; _second < second; _second++)
        {
            // a second with no frames at all also counts, as 0
            _minSecond = Math.Min(_minSecond ?? int.MaxValue, _inSecond);
            _inSecond = 0;
        }
        _inSecond++;
    }

    public FrameRateReport Report()
    {
        var seconds = _first is { } first ? (_last!.Value - first).TotalSeconds : 0;
        var mean = seconds > 0 ? (_frames - 1) / seconds : 0;
        var share = _frames + _dropped > 0 ? (double)_dropped / (_frames + _dropped) : 0;
        var stable = _minSecond >= options.MinSecondFps && share <= options.MaxDroppedShare;
        return new FrameRateReport(_frames, seconds, mean, _minSecond, _dropped, share, _maxGap * 1000, stable);
    }
}
