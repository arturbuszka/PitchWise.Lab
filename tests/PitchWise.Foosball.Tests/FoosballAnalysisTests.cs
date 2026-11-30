using OpenCvSharp;
using PitchWise.Engine;
using PitchWise.Foosball.Vision.Analysis;
using PitchWise.Foosball.Vision.Detection;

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
                using var frame = new Mat(600, 800, MatType.CV_8UC3, Scalar.All(40));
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
        foreach (var file in new[] { AnalysisFolder.SessionFile, AnalysisFolder.WorldStateFile, AnalysisFolder.RenderFile,
                     AnalysisFolder.CalibrationFile, AnalysisFolder.TableFile, AnalysisFolder.EngineFile, AnalysisFolder.TrackerFile })
            Assert.True(File.Exists(Path.Combine(folder, file)), file);
        Assert.Equal(Path.GetFullPath(_video), AnalysisFolder.Load(folder).Video);
        Assert.Equal(Frames, WorldStateReplay.ReadObservations(Path.Combine(folder, AnalysisFolder.WorldStateFile)).Count());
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
    public void ReportsTimePerStageWithinTheTotal()
    {
        var summary = FoosballAnalysis.RunToFolder(_video, AnalysisFolder.ForVideo(_video), _configs, new MovingBall(),
            onFrame: (_, _) => { });

        var t = summary.Timings;
        Assert.Null(t.Detector); // the stand-in does not measure itself
        foreach (var stage in new[] { t.Decode, t.Detect, t.Tracking, t.Overlay, t.Render, t.LiveView })
            Assert.True(stage >= 0);
        Assert.True(t.Decode > 0 && t.Tracking > 0 && t.Render > 0);
        Assert.True(t.Decode + t.Detect + t.Tracking + t.Overlay + t.Render + t.LiveView <= t.Total);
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

    private sealed class MovingBall : IFoosballDetector
    {
        private int _frame;

        public FrameDetections Detect(Mat image) =>
            new(new Detection(new Rect2f(300 + 3 * _frame++, 270, 20, 20), 0.9f), []);

        public void Dispose() { }
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
