using System.Collections.Concurrent;
using OpenCvSharp;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

/// <summary>A camera at 30 fps whose picture gets brighter with every frame, and clips of 1 s before and 0.5 s after.</summary>
public sealed class ClipWriterTests : IDisposable
{
    private const double Fps = 30;

    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-clip-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [RequiresFfmpegFact]
    public void AClipShowsTheTimeAroundTheMoment()
    {
        using var writer = Open();
        // Asked for 0.3 s late, as a goal is. Frames 40-42 are lost by the camera.
        for (var i = 0; i < 90; i++)
        {
            if (i is < 40 or > 42) Add(writer, i);
            if (i == 54) writer.Request(Clip("a"), At(45));
        }

        var report = Assert.Single(writer.Finish());

        Assert.Equal(new ClipReport(Clip("a"), At(45), At(15), At(60), null), report);
        var shades = Shades(Clip("a"));
        Assert.Equal(46, shades.Count);
        for (var i = 0; i < 46; i++) Assert.Equal(Shade(15 + i is >= 40 and <= 42 ? 39 : 15 + i), shades[i], 3.0);
        Assert.Equal([Clip("a")], Directory.GetFiles(_dir)); // no .part
    }

    [RequiresFfmpegFact]
    public void TheMatchMayBeginOrEndWithinAClip()
    {
        using var writer = Open();
        for (var i = 0; i < 60; i++)
        {
            Add(writer, i);
            if (i == 15) writer.Request(Clip("first"), At(6));
            if (i == 59) writer.Request(Clip("last"), At(50));
        }

        var reports = writer.Finish();

        Assert.Equal([(At(0), At(21), null), (At(20), At(59), null)], reports.Select(r => (r.From, r.To, r.Error)));
        Assert.Equal((22, 40), (Shades(Clip("first")).Count, Shades(Clip("last")).Count));
        Assert.Same(reports, writer.Finish());
    }

    [RequiresFfmpegFact]
    public void TwoMomentsCloseTogetherGiveTwoClips()
    {
        using var writer = Open();
        for (var i = 0; i < 90; i++)
        {
            Add(writer, i);
            if (i == 42) writer.Request(Clip("a"), At(40));
            if (i == 52) writer.Request(Clip("b"), At(50));
        }

        Assert.Equal([(At(10), At(55), null), (At(20), At(65), null)], writer.Finish().Select(r => (r.From, r.To, r.Error)));
        Assert.Equal((46, 46), (Shades(Clip("a")).Count, Shades(Clip("b")).Count));
    }

    [RequiresFfmpegFact]
    public void AFailedClipSaysWhyAndLeavesNoFile()
    {
        // The first one fails halfway through its file, the second one works.
        using var writer = Open(Script($"if [ -e '{_dir}/once' ]; then exec ffmpeg \"$@\"; fi; touch '{_dir}/once'; "
            + "for part; do :; done; echo half > \"$part\"; echo 'disk full' >&2; exit 3"));
        for (var i = 0; i < 90; i++)
        {
            Add(writer, i);
            if (i == 42) writer.Request(Clip("a"), At(40));
            if (i == 52) writer.Request(Clip("b"), At(50));
        }

        Assert.Equal(["ffmpeg ended with code 3: disk full", null], writer.Finish().Select(r => r.Error));
        Assert.Equal([Clip("b")], Directory.GetFiles(_dir, "*.mp4*"));
    }

    [RequiresFfmpegFact]
    public void AClipIsToldOfWhileTheMatchGoesOn()
    {
        using var writer = Open();
        using var told = new BlockingCollection<(ClipReport Report, bool Exists)>();
        writer.OnReady = report => told.Add((report, File.Exists(report.Path)));
        for (var i = 0; i < 90; i++)
        {
            Add(writer, i);
            if (i == 42) writer.Request(Clip("a"), At(40));
        }

        Assert.True(told.TryTake(out var first, TimeSpan.FromSeconds(20))); // no Finish yet
        Assert.Equal((new ClipReport(Clip("a"), At(40), At(10), At(55), null), true), first);
        Assert.Equal([first.Report], writer.Finish());
        Assert.Empty(told); // once
    }

    [RequiresFfmpegFact]
    public void AnFfmpegThatHangsIsEndedAndHoldsNobodyUp()
    {
        using var writer = Open(Script("sleep 60"), timeout: TimeSpan.FromSeconds(1));
        for (var i = 0; i < 40; i++) Add(writer, i, noise: true); // more than a pipe holds
        writer.Request(Clip("a"), At(20));

        var adding = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 40; i < 70; i++) Add(writer, i);
        Assert.InRange(adding.Elapsed.TotalSeconds, 0, 0.9); // while ffmpeg hangs

        Assert.Equal("ffmpeg did not finish in 1 s", Assert.Single(writer.Finish()).Error);
        Assert.InRange(adding.Elapsed.TotalSeconds, 0, 20);
        Assert.False(File.Exists(Clip("a")));
    }

    [RequiresFfmpegFact]
    public void WithoutJpegsThereIsNoClip()
    {
        using var writer = Open();
        using var frame = new VideoFrame(0, TimeSpan.Zero, new Mat(2, 2, MatType.CV_8UC3));
        writer.Add(frame);
        writer.Request(Clip("a"), TimeSpan.Zero);

        Assert.Contains("JPEG", Assert.Single(writer.Finish()).Error);
    }

    /// <summary>mpeg4, since every ffmpeg has it; the encoder of the matches may be missing here.</summary>
    private static ClipWriter Open(string ffmpeg = "ffmpeg", TimeSpan? timeout = null) =>
        new(Fps, new ClipOptions(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(0.5), "mpeg4", 4000), ffmpeg, timeout);

    private string Clip(string name) => Path.Combine(_dir, name + ".mp4");

    private static TimeSpan At(int frame) => TimeSpan.FromSeconds(frame / Fps);

    private static double Shade(int index) => 40 + 2 * index;

    private static void Add(ClipWriter writer, int index, bool noise = false)
    {
        using var image = new Mat(240, 320, MatType.CV_8UC3, Scalar.All(Shade(index)));
        if (noise) Cv2.Randu(image, Scalar.All(0), Scalar.All(255));
        Cv2.ImEncode(".jpg", image, out var bytes);
        using var frame = new VideoFrame(index, At(index), image, null, Mat.FromPixelData(1, bytes.Length, MatType.CV_8UC1, bytes).Clone());
        writer.Add(frame);
    }

    private static List<double> Shades(string path)
    {
        using var file = new VideoFileFrameSource(path);
        Assert.Equal(Fps, file.Fps, 3);
        var shades = new List<double>();
        foreach (var frame in file.ReadFrames())
            using (frame)
                shades.Add(frame.Image.Mean().Val0);
        return shades;
    }

    /// <summary>A stand-in for ffmpeg, called with its arguments; the last one is the file to write.</summary>
    private string Script(string body)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var path = Path.Combine(_dir, "ffmpeg.sh");
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
