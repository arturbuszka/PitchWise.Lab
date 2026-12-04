using OpenCvSharp;
using PitchWise.App.Core.Foosball;
using PitchWise.App.Core.Services;
using PitchWise.App.Core.ViewModels;
using PitchWise.Foosball;
using PitchWise.Foosball.Vision.Calibration;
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
        File.WriteAllText(Path.Combine(_configs, "rules.json"), """
            { "shot": { "minKmh": 3, "minGainKmh": 2, "riseSeconds": 0.05, "ownerLookbackSeconds": 0.1,
                        "minTowardGoal": 0.5, "peakSeconds": 0.05, "cooldownSeconds": 0.3,
                        "outcomeSeconds": 1.5, "goalLineMargin": 0, "goalMouthMargin": 0.01, "stopTowardKmh": 1.0,
                        "stopSeconds": 0.1, "blockRodDistance": 0.03, "countFirstRodBlocks": false },
              "goal": { "goalLineMargin": 0, "goalMouthMargin": 0.01, "holdSeconds": 0.3, "returnDistance": 0.02,
                        "rearmDistance": 0.1, "scorerSeconds": 1.5 },
              "heatmap": { "cellSize": 0.015, "pixelsPerMetre": 1000 } }
            """);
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

    [Fact]
    public void ClickedCornersAreSavedAsACalibrationTheAnalysisCanUse()
    {
        File.Delete(AnalysisFolder.CalibrationForVideo(_video));
        using var vm = FoosballCalibrationViewModel.Open(_video, Setup());
        var drawn = 0;
        string? saved = null;
        vm.FrameReady += image => { Assert.Equal(new Size(800, 600), image.Size()); drawn++; };
        vm.Saved += path => saved = path;
        Assert.False(vm.HasPrevious);

        // Left goal on the left of the frame, clicked in a muddled order
        vm.Click(100, 450); vm.Click(100, 100); vm.Click(700, 100);
        Assert.False(vm.SaveCommand.CanExecute(null));
        vm.Click(705, 452);
        vm.Click(702, 449); // a fifth click moves the nearest corner
        vm.Nudge(-2, 1);
        Assert.True(vm.SaveCommand.CanExecute(null));
        vm.SaveCommand.Execute(null);

        Assert.Equal(AnalysisFolder.CalibrationForVideo(_video), saved);
        Assert.Equal(6, drawn);
        var calibration = TableCalibration.Load(saved!, new Size(800, 600), TableModel.Load(Path.Combine(_configs, "table.json")));
        Assert.Equal(new Point2f(700, 450), calibration.Corners[2]);
        var leftGoal = calibration.ToTable(new Point2d(100, 275));
        Assert.Equal(0, leftGoal.X, 1e-6);
    }

    [Fact]
    public void CornersThatMakeNoTableCannotBeSaved()
    {
        using var vm = FoosballCalibrationViewModel.Open(_video, Setup());
        vm.ResetCommand.Execute(null);

        vm.Click(100, 100); vm.Click(700, 450); vm.Click(100, 450); vm.Click(700, 100); // the ends crossed over

        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.StartsWith("These corners", vm.Prompt);
    }

    [Fact]
    public void AnotherRecordingsCalibrationIsOfferedAndLoaded()
    {
        File.Move(AnalysisFolder.CalibrationForVideo(_video), Path.Combine(_dir, "earlier.calib.json"));
        using var vm = FoosballCalibrationViewModel.Open(_video, Setup());
        Assert.Empty(vm.Clicks);
        Assert.Equal("Use earlier.calib.json", vm.PreviousText);

        vm.UsePreviousCommand.Execute(null);

        Assert.Equal(4, vm.Clicks.Count);
        Assert.True(vm.SaveCommand.CanExecute(null));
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
