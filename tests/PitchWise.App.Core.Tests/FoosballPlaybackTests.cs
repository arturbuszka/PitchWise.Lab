using OpenCvSharp;
using PitchWise.App.Core.Foosball;
using PitchWise.App.Core.Playback;
using PitchWise.App.Core.Services;
using PitchWise.App.Core.ViewModels;
using PitchWise.Engine;
using PitchWise.Foosball;

namespace PitchWise.App.Core.Tests;

/// <summary>A tiny real recording plus its analysis folder, played through the renderer and the view-model.</summary>
public sealed class FoosballPlaybackTests : IDisposable
{
    private const int Frames = 30;
    private const double Fps = 30;

    private readonly string _folder = Directory.CreateTempSubdirectory("foosball-playback-").FullName;

    public FoosballPlaybackTests() => Write(stride: 1);

    /// <summary>The recording, and an analysis of every <paramref name="stride"/>-th frame of it, as a live match has at stride 2.</summary>
    private void Write(int stride)
    {
        var video = Path.Combine(_folder, "clip.avi");
        using (var writer = new VideoWriter(video, FourCC.MJPG, Fps, new Size(800, 600)))
            for (var i = 0; i < Frames; i++)
            {
                using var frame = new Mat(600, 800, MatType.CV_8UC3, Scalar.All(i * 8)); // brightness encodes the index
                writer.Write(frame);
            }

        File.WriteAllText(Path.Combine(_folder, AnalysisFolder.TableFile), """
            { "length": 0.585, "width": 0.342, "goalWidth": 0.1, "rods": [
              { "role": "Goalkeeper", "owner": "Left",  "x": 0.064, "figureCount": 1, "figureSpacing": 0 },
              { "role": "Goalkeeper", "owner": "Right", "x": 0.521, "figureCount": 1, "figureSpacing": 0 } ] }
            """);
        File.WriteAllText(Path.Combine(_folder, AnalysisFolder.EngineFile), "{}");
        File.WriteAllText(Path.Combine(_folder, AnalysisFolder.TrackerFile),
            """{ "ballHeight": 0.017, "cameraHeight": 0.615, "outsideMargin": 0.03 }""");
        File.WriteAllText(Path.Combine(_folder, AnalysisFolder.CalibrationFile),
            """{ "imageWidth": 800, "imageHeight": 600, "corners": [[100,100],[700,100],[700,450],[100,450]] }""");
        new AnalysisFolder(video).Save(_folder);
        using var dump = WorldStateJsonl.TryCreate(Path.Combine(_folder, AnalysisFolder.WorldStateFile),
            new WorldStateJsonl.Header(Fps, stride, 0.585, 0.342, false))!;
        for (var i = 0; i < Frames; i += stride)
            dump.Append(new FrameObservation(i, i / Fps, [], new BallObservation(0.3, 0.17, 0.9, true), false));
    }

    [Fact]
    public void RendersTheRequestedFrameAfterASeekAndInOrder()
    {
        using var renderer = FoosballFrameRenderer.Open(_folder);
        renderer.Options = new FoosballOverlayOptions(false, false, false, false, false);
        using var image = new Mat();

        Assert.Equal(Frames, renderer.FrameCount);
        foreach (var index in new[] { 20, 21, 5, 6 })
        {
            Assert.True(renderer.Render(index, image));
            Assert.InRange(image.At<Vec3b>(300, 400).Item0, index * 8 - 4, index * 8 + 4);
        }
        Assert.False(renderer.Render(Frames, image));
    }

    [Fact]
    public void AtStride2EveryFrameOfTheRecordingPlaysWithItsTime()
    {
        Write(stride: 2); // the last observation is frame 28, so frame 29 is past the analysis

        using var vm = new FoosballPlayerViewModel(FoosballFrameRenderer.Open(_folder), "clip", new InlineDispatcher(), new InstantClock());
        var shown = new List<int>();
        vm.FrameReady += f => { lock (shown) shown.Add(f.Index); };

        Assert.Equal(Frames - 1, vm.FrameCount);
        vm.CurrentFrame = 27;
        WaitUntil(() => Count(shown) == 1);
        Assert.Contains("00:00.900", vm.PositionText); // frame 27 of 30 fps, not the 27th observation
        vm.TogglePlayCommand.Execute(null);
        WaitUntil(() => vm.CurrentFrame == Frames - 2);
        Assert.Contains("frame 29/29", vm.PositionText);
    }

    [Fact]
    public void ViewModelPlaysToTheEndAndTogglesRedraw()
    {
        var shown = new List<int>();
        using var vm = new FoosballPlayerViewModel(FoosballFrameRenderer.Open(_folder), "clip", new InlineDispatcher(), new InstantClock());
        vm.FrameReady += f => { lock (shown) shown.Add(f.Index); };

        vm.ShowFirstFrame();
        WaitUntil(() => vm.CurrentFrame == 0 && Count(shown) == 1);
        vm.ShowTrail = false; // redraws the paused frame
        WaitUntil(() => Count(shown) == 2);
        Assert.Equal(0, vm.CurrentFrame);

        vm.TogglePlayCommand.Execute(null);
        WaitUntil(() => vm.CurrentFrame == Frames - 1);
        Assert.Contains("frame 30/30", vm.PositionText);
    }

    private static int Count(List<int> list) { lock (list) return list.Count; }

    private static void WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "timed out");
            Thread.Sleep(5);
        }
    }

    private sealed class InstantClock : IFrameClock
    {
        public void WaitNextFrame(double fps, double rate, CancellationToken ct) { }
    }

    private sealed class InlineDispatcher : IUiDispatcher
    {
        public bool IsOnUiThread => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
