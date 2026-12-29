using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

/// <summary>Timestamps made up in the test, as a camera driver would give them.</summary>
public sealed class FrameRateMeterTests
{
    private const double Fps = 120;
    private static readonly FrameRateOptions Options = new(WarmupSeconds: 1, MinSecondFps: 118, MaxDroppedShare: 0.001, GapPeriods: 1.5);

    [Fact]
    public void EvenFramesAreStable()
    {
        var report = Measure(Frames(seconds: 11));

        Assert.True(report.Stable);
        Assert.Equal(0, report.Dropped);
        Assert.Equal(Fps, report.MeanFps, 3); // TimeSpan rounds to 100 ns ticks
        Assert.InRange(report.MinSecondFps!.Value, 119, 121);
        Assert.Equal(1000 / Fps, report.MaxGapMs, 3);
    }

    [Fact]
    public void TheWarmUpIsLeftOut()
    {
        // the camera starting up: first frame, then nothing for 0.9 s
        var times = new[] { 0.0 }.Concat(Frames(seconds: 11).Where(t => t > 0.9));

        var report = Measure(times);

        Assert.True(report.Stable);
        Assert.True(report.MaxGapMs < 10);
    }

    [Fact]
    public void JitterBelowTheGapThresholdDropsNothing()
    {
        // every other frame 3 ms late, as USB transfers shift the driver's times
        var times = Frames(seconds: 11).Select((t, i) => i % 2 == 1 ? t + 0.003 : t);

        var report = Measure(times);

        Assert.Equal(0, report.Dropped);
        Assert.True(report.Stable);
    }

    [Fact]
    public void AGapCountsTheFramesMissingFromIt()
    {
        // 5 frames lost at 5 s: one gap of 6 periods
        var times = Frames(seconds: 11).Where((t, i) => i is < 600 or > 604).ToList();

        var report = Measure(times);

        Assert.Equal(5, report.Dropped);
        Assert.Equal(6000 / Fps, report.MaxGapMs, 3);
        Assert.False(report.Stable); // 5 of ~1200 is above 0.1%
    }

    [Fact]
    public void ASlowSecondFailsEvenWithoutGaps()
    {
        // 100 fps throughout the third second, evenly, so no gap is long enough to count as a drop
        var times = Frames(seconds: 2).Concat(Enumerable.Range(0, 100).Select(i => 2 + i / 100.0))
            .Concat(Frames(seconds: 8).Select(t => t + 3));

        var report = Measure(times);

        Assert.Equal(0, report.Dropped);
        Assert.InRange(report.MinSecondFps!.Value, 100, 101);
        Assert.False(report.Stable);
    }

    [Fact]
    public void NoWholeSecondIsNotStable()
    {
        var report = Measure(Frames(seconds: 1.5));

        Assert.Null(report.MinSecondFps);
        Assert.False(report.Stable);
    }

    private static IEnumerable<double> Frames(double seconds) =>
        Enumerable.Range(0, (int)(seconds * Fps)).Select(i => i / Fps);

    private static FrameRateReport Measure(IEnumerable<double> seconds)
    {
        var meter = new FrameRateMeter(Fps, Options);
        foreach (var t in seconds) meter.Add(TimeSpan.FromSeconds(t));
        return meter.Report();
    }
}
