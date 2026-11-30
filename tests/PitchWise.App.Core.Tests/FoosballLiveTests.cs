using OpenCvSharp;
using PitchWise.App.Core.Foosball;
using PitchWise.App.Core.Services;
using PitchWise.App.Core.ViewModels;
using PitchWise.Foosball;
using PitchWise.Foosball.Vision.Detection;

namespace PitchWise.App.Core.Tests;

/// <summary>The live analysis view-model on a tiny recording, with a fake detector instead of YOLO.</summary>
public sealed class FoosballLiveTests : IDisposable
{
    private const int Frames = 30;
    private const double Fps = 30;

    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-live-").FullName;
    private readonly string _video;
    private readonly string _configs;

    public FoosballLiveTests()
    {
        _video = Path.Combine(_dir, "clip.avi");
        using (var writer = new VideoWriter(_video, FourCC.MJPG, Fps, new Size(800, 600)))
            for (var i = 0; i < Frames; i++)
            {
                using var frame = new Mat(600, 800, MatType.CV_8UC3, Scalar.All(60));
                writer.Write(frame);
            }

        _configs = Directory.CreateDirectory(Path.Combine(_dir, "configs")).FullName;
        File.WriteAllText(Path.Combine(_configs, "table.json"), """
            { "length": 0.585, "width": 0.342, "goalWidth": 0.1, "rods": [
              { "role": "Goalkeeper", "owner": "Left",  "x": 0.064, "figureCount": 1, "figureSpacing": 0 },
              { "role": "Goalkeeper", "owner": "Right", "x": 0.521, "figureCount": 1, "figureSpacing": 0 } ] }
            """);
        File.WriteAllText(Path.Combine(_configs, "engine.json"), "{}");
        File.WriteAllText(Path.Combine(_configs, "tracker.json"),
            """{ "ballHeight": 0.017, "cameraHeight": 0.615, "outsideMargin": 0.03 }""");
        File.WriteAllText(AnalysisFolder.CalibrationForVideo(_video),
            """{ "imageWidth": 800, "imageHeight": 600, "corners": [[100,100],[700,100],[700,450],[100,450]] }""");
    }

    [Fact]
    public async Task FinishedRunWritesTheFolderShowsFramesAndHandsItOver()
    {
        using var vm = new FoosballLiveViewModel(_video, Setup(), new InlineDispatcher());
        var shown = 0;
        string? finished = null;
        vm.FrameReady += image => { Assert.False(image.Empty()); Interlocked.Increment(ref shown); };
        vm.Finished += folder => finished = folder;

        vm.StartCommand.Execute(null);
        Assert.False(vm.StartCommand.CanExecute(null));
        await vm.Running!;

        Assert.Equal(AnalysisFolder.ForVideo(_video), finished);
        Assert.True(File.Exists(Path.Combine(vm.Folder, AnalysisFolder.SessionFile)));
        Assert.InRange(shown, 1, Frames);
        Assert.False(vm.IsRunning);
        Assert.Equal(1, vm.Progress);
        Assert.StartsWith($"Done: {Frames} frames", vm.StatusText);
    }

    [Fact]
    public async Task FirstSecondsLimitsTheRun()
    {
        using var vm = new FoosballLiveViewModel(_video, Setup(), new InlineDispatcher()) { FirstSeconds = 0.5 };

        vm.Start();
        await vm.Running!;

        Assert.StartsWith("Done: 15 frames", vm.StatusText);
    }

    [Fact]
    public async Task StopLeavesNoFinishedAnalysis()
    {
        using var vm = new FoosballLiveViewModel(_video, Setup(delayMs: 20), new InlineDispatcher());
        var finished = false;
        vm.Finished += _ => finished = true;
        vm.FrameReady += _ => vm.Stop(); // stop as soon as the first frame is on screen

        vm.Start();
        await vm.Running!;

        Assert.False(finished);
        Assert.False(vm.IsRunning);
        Assert.False(File.Exists(Path.Combine(vm.Folder, AnalysisFolder.SessionFile)));
        Assert.StartsWith("Stopped", vm.StatusText);
    }

    private FoosballSetup Setup(int delayMs = 0) => new(_configs, _dir, () => new MovingBall(delayMs));

    private sealed class MovingBall(int delayMs) : IFoosballDetector
    {
        private int _frame;

        public FrameDetections Detect(Mat image)
        {
            if (delayMs > 0) Thread.Sleep(delayMs);
            return new(new Detection(new Rect2f(300 + 3 * _frame++, 270, 20, 20), 0.9f), []);
        }

        public void Dispose() { }
    }

    private sealed class InlineDispatcher : IUiDispatcher
    {
        public bool IsOnUiThread => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
