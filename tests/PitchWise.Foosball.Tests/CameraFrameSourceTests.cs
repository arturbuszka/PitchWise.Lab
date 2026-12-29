using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

public sealed class CameraOptionsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-camera-").FullName;

    [Fact]
    public void LoadsTheRepoConfig()
    {
        var options = CameraOptions.Load(Path.Combine(AppContext.BaseDirectory, "camera.json"));

        Assert.Equal((1280, 720, 120.0, "MJPG"), (options.Width, options.Height, options.Fps, options.FourCC));
        Assert.Equal((200, 128), (options.Exposure, options.Gain));
        Assert.Null(options.Focus);
    }

    private const string Stability =
        """ "stability": { "warmupSeconds": 3, "minSecondFps": 118, "maxDroppedShare": 0.001, "gapPeriods": 1.5 } """;

    [Theory]
    [InlineData("""{ "device": "x", "width": 1280, "height": 720, "fps": 120, "exposur": 80, STABILITY }""")] // misspelt
    [InlineData("""{ "device": "x", "width": 1280, "height": 720, STABILITY }""")] // no fps
    [InlineData("""{ "device": "x", "width": 1280, "height": 720, "fps": 120, "fourCC": "MJPEG", STABILITY }""")]
    [InlineData("""{ "device": "x", "width": 1280, "height": 720, "fps": 120, "exposure": 0, STABILITY }""")]
    [InlineData("""{ "device": "x", "width": 1280, "height": 720, "fps": 120 }""")] // no stability
    [InlineData("""{ "device": "x", "width": 1280, "height": 720, "fps": 120, "stability": { "warmupSeconds": 3 } }""")]
    public void RejectsABrokenConfig(string json)
    {
        var path = Path.Combine(_dir, "camera.json");
        File.WriteAllText(path, json.Replace("STABILITY", Stability));

        Assert.ThrowsAny<Exception>(() => CameraOptions.Load(path));
    }

    [Fact]
    public void AcceptsAMinimalConfig()
    {
        var path = Path.Combine(_dir, "camera.json");
        File.WriteAllText(path, $$"""{ "device": "x", "width": 1280, "height": 720, "fps": 120, {{Stability}} }""");

        Assert.Equal(118, CameraOptions.Load(path).Stability!.MinSecondFps);
    }

    [Fact]
    public void ANameFindsTheCaptureNodeOfThatCamera()
    {
        Node("video0", "HP TrueVision HD Camera: HP Tru", 0);
        Node("video1", "HP TrueVision HD Camera: HP Tru", 1);
        Node("video3", "DECXIN Camera: DECXIN Camera", 1); // metadata node, listed before the capture one
        Node("video10", "DECXIN Camera: DECXIN Camera", 0);

        Assert.Equal("/dev/video10", Options("decxin").ResolveDevice(_dir));
        Assert.Equal("/dev/video0", Options("TrueVision").ResolveDevice(_dir));
        Assert.Equal("/dev/video7", Options("/dev/video7").ResolveDevice(_dir));
        Assert.Throws<IOException>(() => Options("Logitech").ResolveDevice(_dir));
    }

    private static CameraOptions Options(string device) => new(device, 1280, 720, 120);

    private void Node(string name, string cameraName, int index)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, name)).FullName;
        File.WriteAllText(Path.Combine(dir, "name"), cameraName + "\n");
        File.WriteAllText(Path.Combine(dir, "index"), index + "\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}

/// <summary>Needs the camera from <c>camera.json</c> plugged in; skipped otherwise.</summary>
public sealed class CameraFrameSourceTests
{
    [RequiresCameraFact]
    public void GivesFramesOfTheConfiguredSizeWithRisingDriverTimes()
    {
        var options = CameraOptions.Load(Path.Combine(AppContext.BaseDirectory, "camera.json"));
        using var source = new CameraFrameSource(options);

        Assert.Empty(source.Mismatches);
        Assert.Null(source.FrameCount);
        var times = new List<TimeSpan>();
        foreach (var frame in source.ReadFrames().Take(60))
            using (frame)
            {
                Assert.Equal((options.Width, options.Height), (frame.Image.Width, frame.Image.Height));
                Assert.Equal(times.Count, frame.Index);
                Assert.Equal((0xFF, 0xD8), (frame.Jpeg!.At<byte>(0, 0), frame.Jpeg.At<byte>(0, 1))); // a JPEG's first bytes
                times.Add(frame.Timestamp);
            }

        Assert.Equal(TimeSpan.Zero, times[0]);
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.True(pair.Second > pair.First));
        // Median, because the first frames may come after a pause while the camera starts up.
        var gaps = times.Zip(times.Skip(1), (a, b) => (b - a).TotalSeconds).Order().ToList();
        Assert.InRange(gaps[gaps.Count / 2], 0.5 / options.Fps, 2.0 / options.Fps);
    }
}

internal sealed class RequiresCameraFactAttribute : FactAttribute
{
    public RequiresCameraFactAttribute()
    {
        try
        {
            CameraOptions.Load(Path.Combine(AppContext.BaseDirectory, "camera.json")).ResolveDevice();
        }
        catch (IOException e)
        {
            Skip = e.Message;
        }
    }
}
