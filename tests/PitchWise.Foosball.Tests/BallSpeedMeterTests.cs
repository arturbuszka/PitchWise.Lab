using PitchWise.Engine;
using PitchWise.Foosball.Vision.Tracking;

namespace PitchWise.Foosball.Tests;

public class BallSpeedMeterTests
{
    private const double Fps = 240;
    private static readonly BallSpeedOptions Options = new(SmoothingSeconds: 0.03, MinKmh: 1.0, GapSeconds: 0.05, SettleSeconds: 0.02);

    [Fact]
    public void SteadySpeedIsInKmh()
    {
        var meter = new BallSpeedMeter(Options);

        var kmh = Feed(meter, 0, 48, speed: 2.0);

        Assert.Equal(7.2, kmh!.Value, 6);
    }

    /// <summary>Through the real filter and the repo's settings: ±2 mm detector jitter on a resting ball, at 240 fps.</summary>
    [Fact]
    public void JitterOnAStillBallReadsAsZero()
    {
        var engine = FoosballEngineConfig.Load(Path.Combine(AppContext.BaseDirectory, "engine.json"),
            TableModel.Load(Path.Combine(AppContext.BaseDirectory, "table.json")));
        var filter = new BallFilter(engine);
        var meter = new BallSpeedMeter(TrackerOptions.Load(Path.Combine(AppContext.BaseDirectory, "tracker.json")).Speed);
        var random = new Random(1);

        var shown = new List<double?>();
        for (var i = 0; i < 480; i++)
        {
            var t = i / Fps;
            var state = filter.Step(new BallObservation(0.3 + Jitter(random), 0.17 + Jitter(random), 0.9, true), t);
            if (i >= 48) shown.Add(meter.Step(state, t)); // past the filter's own start
            else meter.Step(state, t);
        }

        Assert.All(shown, kmh => Assert.Equal(0, kmh));
    }

    [Fact]
    public void FollowsAShotWithinAFewTimeConstants()
    {
        var meter = new BallSpeedMeter(Options);
        Feed(meter, 0, 24, speed: 0);

        var afterOne = Feed(meter, 24, (int)(Options.SmoothingSeconds * Fps), speed: 5.0);
        var afterThree = Feed(meter, 24 + (int)(Options.SmoothingSeconds * Fps), (int)(2 * Options.SmoothingSeconds * Fps), speed: 5.0);

        Assert.InRange(afterOne!.Value, 0.55 * 18, 0.7 * 18); // 1 - 1/e of 18 km/h
        Assert.InRange(afterThree!.Value, 0.93 * 18, 18);
    }

    [Fact]
    public void LostBallHasNoSpeedAndStartsAfresh()
    {
        var meter = new BallSpeedMeter(Options);
        Feed(meter, 0, 24, speed: 5.0);

        Assert.Null(meter.Step(new BallState(0, 0, 0, 0, 5.0, true, 0), 24 / Fps));
        Assert.Null(Feed(meter, 25, 5, speed: 1.0)); // settling, 20 ms
        Assert.Equal(3.6, Feed(meter, 30, 1, speed: 1.0)!.Value, 6); // not pulled towards 18 km/h
    }

    /// <summary>Film 5, frame 7263: a ball stuck to the wrong figure for half a second snaps to the real one.</summary>
    [Fact]
    public void JumpAfterAGapIsNotTakenForAShot()
    {
        var meter = new BallSpeedMeter(Options);
        Feed(meter, 0, 24, speed: 0);
        var during = Feed(meter, 24, 120, speed: 0, predicted: true, confidence: 0.2);

        double?[] after = [.. new[] { 36.0, 24.0, 12.0, 4.0, 0.4, 0.1, 0.1 }.Select((kmh, i) =>
            meter.Step(Ball(kmh / 3.6), (144 + i) / Fps))];

        Assert.Null(during);
        Assert.All(after[..4], Assert.Null);
        Assert.All(after[5..], kmh => Assert.Equal(0, kmh));
    }

    [Fact]
    public void ShortGapKeepsTheSpeed()
    {
        var meter = new BallSpeedMeter(Options);
        Feed(meter, 0, 48, speed: 2.0);

        var hidden = Feed(meter, 48, 6, speed: 2.0, predicted: true); // 25 ms under a figure
        var back = Feed(meter, 54, 1, speed: 2.0);

        Assert.Equal(7.2, hidden!.Value, 6);
        Assert.Equal(7.2, back!.Value, 6);
    }

    private static double? Feed(BallSpeedMeter meter, int from, int frames, double speed, bool predicted = false,
        double confidence = 0.9)
    {
        double? kmh = null;
        for (var i = from; i < from + frames; i++) kmh = meter.Step(Ball(speed, predicted, confidence), i / Fps);
        return kmh;
    }

    private static BallState Ball(double speed, bool predicted = false, double confidence = 0.9) =>
        new(0.3, 0.17, speed, 0, speed, predicted, confidence);

    private static double Jitter(Random random) => (random.NextDouble() * 2 - 1) * 0.002;
}
