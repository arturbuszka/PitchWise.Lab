using OpenCvSharp;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

public sealed class ReplayCameraSourceTests : IDisposable
{
    private const int Frames = 20;
    private const double Fps = 100;

    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-replay-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void GivesTheRecordingsFramesAndTimes()
    {
        var video = Record(FourCC.MJPG);
        using var file = new VideoFileFrameSource(video);
        using var replay = new ReplayCameraSource(video);

        Assert.Equal((file.Fps, file.Width, file.Height, (long?)null), (replay.Fps, replay.Width, replay.Height, replay.FrameCount));
        var expected = Read(file);
        var actual = Read(replay);

        Assert.Equal(Frames, actual.Count);
        Assert.Equal(expected.Select(f => (f.Index, f.Timestamp)), actual.Select(f => (f.Index, f.Timestamp)));
        Assert.All(expected.Zip(actual), p => Assert.Equal(p.First.Shade, p.Second.Shade, 1.5));
    }

    [Fact]
    public void FramesCarryTheirOwnJpeg()
    {
        using var replay = new ReplayCameraSource(Record(FourCC.MJPG));
        var frames = replay.ReadFrames().ToList(); // all at once: one shared buffer would hold the last picture

        Assert.All(frames, f =>
        {
            using var decoded = Cv2.ImDecode(f.Jpeg!, ImreadModes.Color);
            Assert.Equal(0, Cv2.Norm(decoded, f.Image));
        });
        Assert.Equal(Frames, frames.Select(f => f.Image.Mean().Val0).Distinct().Count());
        frames.ForEach(f => f.Dispose());
        Assert.All(frames, f => Assert.True(f.Jpeg!.IsDisposed));
    }

    [Fact]
    public void AFrameComesNoEarlierThanItsCaptureTime()
    {
        using var replay = new ReplayCameraSource(Record(FourCC.MJPG));
        var frames = new List<(TimeSpan Timestamp, TimeSpan CapturedAt, TimeSpan Arrived)>();
        foreach (var frame in replay.ReadFrames())
            using (frame)
                frames.Add((frame.Timestamp, frame.CapturedAt!.Value, VideoFrame.MonotonicNow));

        Assert.All(frames, f => Assert.True(f.Arrived >= f.CapturedAt));
        // Capture times keep the recording's spacing, however late the frames were read.
        Assert.All(frames, f => Assert.Equal((f.Timestamp - frames[0].Timestamp).TotalMilliseconds,
            (f.CapturedAt - frames[0].CapturedAt).TotalMilliseconds, 3));
        Assert.True(frames[^1].Arrived - frames[0].CapturedAt >= TimeSpan.FromSeconds((Frames - 1) / Fps) - TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public void RejectsAMissingFileAndOtherFormats()
    {
        Assert.Throws<FileNotFoundException>(() => new ReplayCameraSource(Path.Combine(_dir, "none.avi")));
        Assert.Throws<InvalidDataException>(() => new ReplayCameraSource(Record(FourCC.FromString("mp4v"), "clip.mp4")));
    }

    private static List<(long Index, TimeSpan Timestamp, double Shade)> Read(IFrameSource source)
    {
        var frames = new List<(long, TimeSpan, double)>();
        foreach (var frame in source.ReadFrames())
            using (frame)
                frames.Add((frame.Index, frame.Timestamp, frame.Image.Mean().Val0));
        return frames;
    }

    /// <summary>A shade per frame, so a test can tell the frames apart.</summary>
    private string Record(int fourcc, string name = "clip.avi")
    {
        var path = Path.Combine(_dir, name);
        using var writer = new VideoWriter(path, fourcc, Fps, new Size(320, 240));
        Assert.True(writer.IsOpened());
        for (var i = 0; i < Frames; i++)
        {
            using var frame = new Mat(240, 320, MatType.CV_8UC3, Scalar.All(40 + 8 * i));
            writer.Write(frame);
        }
        return path;
    }
}
