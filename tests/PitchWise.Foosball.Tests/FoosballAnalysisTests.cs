using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using PitchWise.Engine;
using PitchWise.Foosball.Vision.Analysis;
using PitchWise.Foosball.Vision.Detection;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

/// <summary>Runs the whole pass over a tiny generated recording, with a stand-in detector instead of the model.</summary>
public sealed class FoosballAnalysisTests : IDisposable
{
    private const int Frames = 20;

    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-analysis-").FullName;
    private readonly string _video;
    private readonly AnalysisConfigs _configs;

    public FoosballAnalysisTests()
    {
        _video = Path.Combine(_dir, "clip.avi");
        using (var writer = new VideoWriter(_video, FourCC.MJPG, 30, new Size(800, 600)))
            for (var i = 0; i < Frames; i++)
            {
                // a shade per frame, so a test can tell which frame a prepared input came from
                using var frame = new Mat(600, 800, MatType.CV_8UC3, Scalar.All(40 + 8 * i));
                writer.Write(frame);
            }

        var calibration = Path.Combine(_dir, "clip.calib.json");
        File.WriteAllText(calibration,
            """{ "imageWidth": 800, "imageHeight": 600, "corners": [[100,100],[700,100],[700,450],[100,450]] }""");
        _configs = AnalysisConfigs.FromDirectory(AppContext.BaseDirectory, calibration);
    }

    [Fact]
    public void WritesACompleteFolderAndReportsProgressToTheEnd()
    {
        var folder = AnalysisFolder.ForVideo(_video);
        var progress = new List<AnalysisProgress>();

        var summary = FoosballAnalysis.RunToFolder(_video, folder, _configs, new MovingBall(), onFrame: (image, p) =>
        {
            Assert.False(image.Empty());
            progress.Add(p);
        });

        Assert.Equal(Frames, summary.Processed);
        Assert.Equal(Frames, progress.Count);
        Assert.Equal(1.0, progress[^1].Fraction);
        foreach (var file in new[] { AnalysisFolder.SessionFile, AnalysisFolder.WorldStateFile, AnalysisFolder.ResultFile, AnalysisFolder.RenderFile,
                     AnalysisFolder.CalibrationFile, AnalysisFolder.TableFile, AnalysisFolder.EngineFile, AnalysisFolder.TrackerFile,
                     AnalysisFolder.RulesFile, AnalysisFolder.HeatmapFile })
            Assert.True(File.Exists(Path.Combine(folder, file)), file);
        Assert.Equal(Path.GetFullPath(_video), AnalysisFolder.Load(folder).Video);
        Assert.Equal(Frames, WorldStateReplay.ReadObservations(Path.Combine(folder, AnalysisFolder.WorldStateFile)).Count());

        var result = FoosballResult.Load(Path.Combine(folder, AnalysisFolder.ResultFile));
        Assert.Equal(Frames / 30.0, result.DurationSeconds, 3);
        var p = result.Possession;
        Assert.True(p.BallVisibleSeconds > 0);
        Assert.Equal(1.0, p.Left.Share + p.Right.Share + p.Loose.Share + p.Contested.Share, 9);
        Assert.NotNull(result.Shots);
    }

    [Fact]
    public void WithoutRenderTheFolderHasNoVideoAndTheSameObservations()
    {
        var folder = AnalysisFolder.ForVideo(_video);
        FoosballAnalysis.RunToFolder(_video, folder, _configs, new MovingBall());
        var withRender = File.ReadAllLines(Path.Combine(folder, AnalysisFolder.WorldStateFile)).Skip(1).ToList();
        var shown = 0;

        FoosballAnalysis.RunToFolder(_video, folder, _configs, new MovingBall(), writeRender: false,
            frameInterval: TimeSpan.FromHours(1), onFrame: (_, _) => shown++);

        Assert.False(File.Exists(Path.Combine(folder, AnalysisFolder.RenderFile))); // the earlier one is gone too
        Assert.True(File.Exists(Path.Combine(folder, AnalysisFolder.SessionFile)));
        Assert.Equal(withRender, File.ReadAllLines(Path.Combine(folder, AnalysisFolder.WorldStateFile)).Skip(1));
        Assert.Equal(1, shown); // only the first frame, the interval never passes
    }

    [Fact]
    public void AnEndlessSourceGivesTheSameObservationsWithUnknownProgress()
    {
        var folder = AnalysisFolder.ForVideo(_video);
        FoosballAnalysis.RunToFolder(_video, folder, _configs, new MovingBall(), writeRender: false);
        var fromFile = File.ReadAllLines(Path.Combine(folder, AnalysisFolder.WorldStateFile));
        var worldState = Path.Combine(_dir, "camera.jsonl");
        var progress = new List<AnalysisProgress>();

        using (var source = new UncountedSource(new VideoFileFrameSource(_video)))
            FoosballAnalysis.Run(source, null, worldState, _configs, new MovingBall(), onFrame: (_, p) => progress.Add(p));

        Assert.Equal(fromFile, File.ReadAllLines(worldState));
        Assert.Equal(Frames, progress.Count);
        Assert.All(progress, p => Assert.Equal((0, 0.0), (p.Planned, p.Fraction)));
    }

    [Fact]
    public void ALiveSourceOneFrameAheadGivesTheSameWorldStateAsTheRecording()
    {
        var folder = AnalysisFolder.ForVideo(_video);
        FoosballAnalysis.RunToFolder(_video, folder, _configs, new MovingBall(), stride: 2, writeRender: false);
        var worldState = Path.Combine(_dir, "live.jsonl");

        // A queue for every frame, so none is dropped however the threads run.
        using (var source = new LiveFrameSource(new VideoFileFrameSource(_video), stride: 2, queueLength: Frames, gapPeriods: 1.5))
            FoosballAnalysis.Run(source, null, worldState, _configs, new MovingBall(), stride: 2, readAhead: 1);

        Assert.Equal(File.ReadAllLines(Path.Combine(folder, AnalysisFolder.WorldStateFile)), File.ReadAllLines(worldState));
    }

    [Fact]
    public void EveryAnalysedFrameIsGivenAsAnObservationWithItsCaptureTime()
    {
        var worldState = Path.Combine(_dir, "observed.jsonl");
        var observed = new List<(FrameObservation Observation, TimeSpan? CapturedAt)>();

        using (var source = new LiveFrameSource(new VideoFileFrameSource(_video), stride: 2, queueLength: Frames, gapPeriods: 1.5))
            FoosballAnalysis.Run(source, null, worldState, _configs, new MovingBall(), stride: 2, readAhead: 1,
                onObservation: (observation, capturedAt) => observed.Add((observation, capturedAt)));

        var written = WorldStateReplay.ReadObservations(worldState).ToList();
        Assert.Equal(Frames / 2, observed.Count);
        Assert.Equal(written.Select(o => o.FrameIndex), observed.Select(o => o.Observation.FrameIndex));
        Assert.All(written.Zip(observed), pair =>
        {
            Assert.Equal(pair.First.TimestampSeconds, pair.Second.Observation.TimestampSeconds, 6);
            Assert.Equal(pair.First.Ball.X, pair.Second.Observation.Ball.X, 6);
            Assert.Equal(pair.First.Players.Count, pair.Second.Observation.Players.Count);
        });
        Assert.All(observed, o => Assert.True(o.CapturedAt <= VideoFrame.MonotonicNow)); // false for null too
    }

    [Fact]
    public void ARecordingsObservationsHaveNoCaptureTimeAndNeedNoWorldStateFile()
    {
        var captured = new List<TimeSpan?>();

        using (var source = new VideoFileFrameSource(_video))
            FoosballAnalysis.Run(source, null, null, _configs, new MovingBall(), onObservation: (_, at) => captured.Add(at));

        Assert.Equal(Frames, captured.Count);
        Assert.All(captured, at => Assert.Null(at));
    }

    [Fact]
    public void RejectsReadingAheadLessThanOneFrame()
    {
        using var source = new VideoFileFrameSource(_video);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FoosballAnalysis.Run(source, null, null, _configs, new MovingBall(), readAhead: 0));
    }

    [Fact]
    public void MaxFramesBoundsTheProgressOfAnEndlessSource()
    {
        var progress = new List<AnalysisProgress>();

        using (var source = new UncountedSource(new VideoFileFrameSource(_video)))
            FoosballAnalysis.Run(source, null, null, _configs, new MovingBall(), maxFrames: 5, onFrame: (_, p) => progress.Add(p));

        Assert.Equal(5, progress.Count);
        Assert.Equal((5, 1.0), (progress[^1].Planned, progress[^1].Fraction));
    }

    [Fact]
    public void ReportsTimePerStageWithinTheTotal()
    {
        var summary = FoosballAnalysis.RunToFolder(_video, AnalysisFolder.ForVideo(_video), _configs, new MovingBall(),
            onFrame: (_, _) => { });

        var t = summary.Timings;
        Assert.Null(t.Detector); // the stand-in does not measure itself
        foreach (var stage in new[] { t.Decode, t.WaitForFrame, t.Detect, t.Tracking, t.Overlay, t.Render, t.LiveView })
            Assert.True(stage >= 0);
        Assert.True(t.Decode > 0 && t.Tracking > 0 && t.Render > 0);
        // decoding runs on the reading thread, alongside the main loop's stages
        Assert.True(t.Decode <= t.Total);
        Assert.True(t.WaitForFrame + t.Detect + t.Tracking + t.Overlay + t.Render + t.LiveView <= t.Total);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void PreparedInputsReachTheDetectorWithTheirOwnFrame(int stride)
    {
        var detector = new PreparingBall();

        var summary = FoosballAnalysis.RunToFolder(_video, AnalysisFolder.ForVideo(_video), _configs, detector, stride);

        Assert.Equal((Frames + stride - 1) / stride, summary.Processed);
        Assert.Equal(summary.Processed, detector.Detected);
        Assert.Equal(0, detector.Mismatched);
        Assert.Equal(detector.Prepared, detector.Released);
    }

    [Fact]
    public void PreparedObservationsMatchUnprepared()
    {
        var folder = AnalysisFolder.ForVideo(_video);
        FoosballAnalysis.RunToFolder(_video, folder, _configs, new MovingBall(), writeRender: false);
        var unprepared = File.ReadAllLines(Path.Combine(folder, AnalysisFolder.WorldStateFile));

        FoosballAnalysis.RunToFolder(_video, folder, _configs, new PreparingBall(), writeRender: false);

        Assert.Equal(unprepared, File.ReadAllLines(Path.Combine(folder, AnalysisFolder.WorldStateFile)));
    }

    [Fact]
    public void ReadingErrorSurfacesAndReturnsEveryInput()
    {
        var folder = AnalysisFolder.ForVideo(_video);
        var detector = new PreparingBall(failAt: 5);

        Assert.Throws<InvalidDataException>(() => FoosballAnalysis.RunToFolder(_video, folder, _configs, detector));

        Assert.False(File.Exists(Path.Combine(folder, AnalysisFolder.SessionFile)));
        Assert.Equal(detector.Prepared, detector.Released);
    }

    [Fact]
    public void StoppedRunReturnsEveryInput()
    {
        var detector = new PreparingBall();
        using var stop = new CancellationTokenSource();

        Assert.ThrowsAny<OperationCanceledException>(() => FoosballAnalysis.RunToFolder(_video,
            AnalysisFolder.ForVideo(_video), _configs, detector,
            onFrame: (_, p) => { if (p.Processed == 5) stop.Cancel(); }, cancellation: stop.Token));

        Assert.True(detector.Prepared >= 5);
        Assert.Equal(detector.Prepared, detector.Released);
    }

    [Fact]
    public void StopsAfterMaxFrames()
    {
        var summary = FoosballAnalysis.RunToFolder(_video, AnalysisFolder.ForVideo(_video), _configs, new MovingBall(), maxFrames: 7);

        Assert.Equal(7, summary.Processed);
    }

    [Fact]
    public void StoppedRunLeavesNoSession()
    {
        var folder = AnalysisFolder.ForVideo(_video);
        FoosballAnalysis.RunToFolder(_video, folder, _configs, new MovingBall()); // an earlier, finished run
        using var stop = new CancellationTokenSource();

        Assert.ThrowsAny<OperationCanceledException>(() => FoosballAnalysis.RunToFolder(_video, folder, _configs, new MovingBall(),
            onFrame: (_, p) => { if (p.Processed == 5) stop.Cancel(); }, cancellation: stop.Token));

        Assert.False(File.Exists(Path.Combine(folder, AnalysisFolder.SessionFile)));
    }

    [Fact]
    public void ConventionsPutEverythingBesideTheRecording()
    {
        Assert.Equal(Path.Combine(_dir, "clip.foosball"), AnalysisFolder.ForVideo(_video));
        Assert.Equal(Path.Combine(_dir, "clip.calib.json"), AnalysisFolder.CalibrationForVideo(_video));
    }

    /// <summary>
    /// Like <see cref="MovingBall"/>, but prepares inputs on the reading thread. Each input carries its
    /// frame's shade, so a frame paired with another frame's input shows up.
    /// </summary>
    private sealed class PreparingBall(int failAt = -1) : IFoosballDetector
    {
        private readonly MovingBall _ball = new();
        private int _prepared, _released;

        public int Prepared => Volatile.Read(ref _prepared);
        public int Released => Volatile.Read(ref _released);
        public int Detected { get; private set; }
        public int Mismatched { get; private set; }

        public FrameDetections Detect(Mat image) => throw new InvalidOperationException("expected a prepared input");

        public DetectorInput? Prepare(Mat image)
        {
            if (Prepared == failAt) throw new InvalidDataException("broken frame");
            Interlocked.Increment(ref _prepared);
            return new DetectorInput(new DenseTensor<float>([1]), (float)image.Mean().Val0, 0, 0,
                () => Interlocked.Increment(ref _released));
        }

        public FrameDetections Detect(Mat image, DetectorInput? input)
        {
            Detected++;
            if (input is null || Math.Abs(image.Mean().Val0 - input.Scale) > 1e-3) Mismatched++;
            return _ball.Detect(image);
        }

        public void Dispose() { }
    }

    /// <summary>A recording that hides its length, as a live camera would.</summary>
    private sealed class UncountedSource(IFrameSource inner) : IFrameSource
    {
        public double Fps => inner.Fps;
        public int Width => inner.Width;
        public int Height => inner.Height;
        public long? FrameCount => null;
        public IEnumerable<VideoFrame> ReadFrames() => inner.ReadFrames();
        public void Dispose() => inner.Dispose();
    }

    private sealed class MovingBall : IFoosballDetector
    {
        private int _frame;

        public FrameDetections Detect(Mat image) =>
            new(new Detection(new Rect2f(300 + 3 * _frame++, 270, 20, 20), 0.9f), []);

        public void Dispose() { }
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
