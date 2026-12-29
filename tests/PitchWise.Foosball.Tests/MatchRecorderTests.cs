using OpenCvSharp;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

public sealed class MatchRecorderTests : IDisposable
{
    private const double Fps = 120;

    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-recorder-").FullName;
    private readonly string _video;

    public MatchRecorderTests() => _video = Path.Combine(_dir, "match.avi");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [RequiresFfmpegFact]
    public void TheRecordingHasEveryFrameAtItsTime()
    {
        using var recorder = new MatchRecorder(_video, Fps, queueLength: 100);
        // Frames 10-14 are lost by the camera.
        foreach (var i in Enumerable.Range(0, 30).Where(i => i is < 10 or > 14)) Add(recorder, i);

        Assert.Equal(new RecordingReport(30, 5, 0, 0, null), recorder.Finish());

        using var file = new VideoFileFrameSource(_video);
        Assert.Equal((Fps, 30L), (file.Fps, file.FrameCount));
        var frames = Read(file);
        Assert.Equal(30, frames.Count);
        Assert.All(frames, f => Assert.Equal(f.Index / Fps, f.Seconds, 3));
        Assert.All(frames, f => Assert.Equal(Shade(f.Index is >= 10 and <= 14 ? 9 : (int)f.Index), f.Shade, 1.5));
    }

    [RequiresFfmpegFact]
    public void AFullQueueDropsFramesButKeepsTheTime()
    {
        var go = Path.Combine(_dir, "go");
        using var recorder = new MatchRecorder(_video, Fps, queueLength: 3,
            Script($"until [ -e '{go}' ]; do sleep 0.01; done; exec ffmpeg \"$@\""));
        // Bigger than a pipe holds, so nothing is written while the script waits.
        for (var i = 0; i < 20; i++) Add(recorder, i, noise: true);
        var lost = recorder.Dropped;
        File.WriteAllText(go, "");
        Assert.True(SpinWait.SpinUntil(() =>
        {
            var before = recorder.Dropped;
            Add(recorder, 29);
            return recorder.Dropped == before; // there was room again
        }, TimeSpan.FromSeconds(10)));

        var report = recorder.Finish();

        Assert.Null(report.Error);
        Assert.InRange(lost, 16, 17); // three wait, one may be with the writer
        Assert.Equal(30, report.Frames);
        Assert.Equal(20 - lost + 1, report.Frames - report.Repeated);
        using var file = new VideoFileFrameSource(_video);
        Assert.Equal(Shade(29), Read(file)[^1].Shade, 1.5);
    }

    [RequiresFfmpegFact]
    public void WhenFfmpegFailsTheRecordingEndsWithItsReason()
    {
        using var recorder = new MatchRecorder(_video, Fps, queueLength: 10, Script("echo 'disk full' >&2; exit 3"));

        Assert.True(SpinWait.SpinUntil(() =>
        {
            Add(recorder, 0, noise: true);
            return recorder.Error is not null;
        }, TimeSpan.FromSeconds(10)));

        var report = recorder.Finish();
        Assert.Equal("ffmpeg ended with code 3: disk full", report.Error);
        Assert.Same(report, recorder.Finish());
    }

    [RequiresFfmpegFact]
    public void AnExistingRecordingIsNotOverwritten()
    {
        File.WriteAllText(_video, "mine");
        using var recorder = new MatchRecorder(_video, Fps, queueLength: 10);

        Assert.NotNull(recorder.Finish().Error);
        Assert.Equal("mine", File.ReadAllText(_video));
    }

    [RequiresFfmpegFact]
    public void AFrameWithoutAJpegIsAnError()
    {
        using var recorder = new MatchRecorder(_video, Fps, queueLength: 10);
        using var frame = new VideoFrame(0, TimeSpan.Zero, new Mat(2, 2, MatType.CV_8UC3));

        recorder.Add(frame);

        Assert.Contains("JPEG", recorder.Error);
    }

    [Fact]
    public void AMissingProgramIsKnownAtOnce() =>
        Assert.Throws<FileNotFoundException>(() => MatchRecorder.FindProgram("no-such-program"));

    private static int Shade(int index) => 40 + 6 * index;

    private static void Add(MatchRecorder recorder, int index, bool noise = false)
    {
        using var image = new Mat(480, 640, MatType.CV_8UC3, Scalar.All(Shade(index)));
        if (noise) Cv2.Randu(image, Scalar.All(0), Scalar.All(255));
        Cv2.ImEncode(".jpg", image, out var bytes);
        // The frame goes away right after, as in the analysis, so the recorder must have its own copy.
        using var frame = new VideoFrame(index, TimeSpan.FromSeconds(index / Fps), image, null, Mat.FromPixelData(1, bytes.Length, MatType.CV_8UC1, bytes).Clone());
        recorder.Add(frame);
    }

    private static List<(long Index, double Seconds, double Shade)> Read(IFrameSource source)
    {
        var frames = new List<(long, double, double)>();
        foreach (var frame in source.ReadFrames())
            using (frame)
                frames.Add((frame.Index, frame.Timestamp.TotalSeconds, frame.Image.Mean().Val0));
        return frames;
    }

    /// <summary>A stand-in for ffmpeg, called with its arguments.</summary>
    private string Script(string body)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var path = Path.Combine(_dir, "ffmpeg.sh");
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}

/// <summary>Skipped where a match cannot be recorded: no ffmpeg, or no setsid (Windows).</summary>
internal sealed class RequiresFfmpegFactAttribute : FactAttribute
{
    public RequiresFfmpegFactAttribute()
    {
        try
        {
            MatchRecorder.FindProgram("ffmpeg");
            MatchRecorder.FindProgram("setsid");
        }
        catch (FileNotFoundException e)
        {
            Skip = e.Message;
        }
    }
}
