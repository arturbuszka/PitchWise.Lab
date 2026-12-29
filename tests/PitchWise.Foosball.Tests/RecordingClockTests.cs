using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

public sealed class RecordingClockTests
{
    private const double Fps = 120;

    [Fact]
    public void AnEvenCameraFillsEveryPlaceOnce()
    {
        var result = Run(Enumerable.Range(0, 1200).Select(i => i / Fps));

        Assert.Equal((1200L, 0L, 0), (result.Length, result.Repeated, result.Skipped));
    }

    [Fact]
    public void AFastCameraWithJitterStaysInPlaceFor15Minutes()
    {
        // The DECXIN: 0.07% fast, with driver times off by up to 0.22 of a frame each way.
        var random = new Random(1);
        var times = Enumerable.Range(0, 108_000).Select(i => (i + 0.44 * (random.NextDouble() - 0.5)) / (Fps * 1.0007)).ToList();

        var result = Run(times);

        Assert.InRange(result.Skipped, 73, 78); // 0.07% of the frames, about one in 12 s
        Assert.InRange(result.Repeated, 0, 2);
        Assert.InRange(result.WorstError, 0, 0.75);
        Assert.InRange(result.Length / Fps, times[^1] - 0.02, times[^1] + 0.02);
    }

    [Fact]
    public void LostFramesLeaveTheirPlacesToTheFrameBefore()
    {
        var clock = new RecordingClock(Fps);
        Assert.True(clock.Place(TimeSpan.Zero, out var missing));
        Assert.Equal(0, missing);

        Assert.True(clock.Place(TimeSpan.FromSeconds(1), out missing)); // the 121st place

        Assert.Equal((119L, 121L), (missing, clock.Length));
    }

    [Fact]
    public void AFrameFromThePastIsLeftOut()
    {
        var clock = new RecordingClock(Fps);
        clock.Place(TimeSpan.FromSeconds(1), out _);

        Assert.False(clock.Place(TimeSpan.FromSeconds(0.5), out _));
        Assert.Equal(121, clock.Length);
    }

    private static (long Length, long Repeated, int Skipped, double WorstError) Run(IEnumerable<double> seconds)
    {
        var clock = new RecordingClock(Fps);
        var (repeated, skipped, worst) = (0L, 0, 0.0);
        foreach (var s in seconds)
        {
            var time = TimeSpan.FromSeconds(Math.Max(s, 0));
            if (!clock.Place(time, out var missing))
            {
                skipped++;
                continue;
            }
            repeated += missing;
            worst = Math.Max(worst, Math.Abs(time.TotalSeconds * Fps - (clock.Length - 1)));
        }
        return (clock.Length, repeated, skipped, worst);
    }
}
