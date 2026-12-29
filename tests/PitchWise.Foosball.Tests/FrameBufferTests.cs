using OpenCvSharp;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

public sealed class FrameBufferTests
{
    [Fact]
    public void GivesTheFramesBetweenTwoTimes()
    {
        using var buffer = new FrameBuffer(TimeSpan.FromSeconds(5));
        for (var i = 0; i < 10; i++) Add(buffer, i);

        using var clip = buffer.Take(TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(8));

        Assert.Equal(3, clip.Count);
        Assert.Equal([6, 7, 8], clip.Frames.Select(f => f.Timestamp.TotalSeconds));
        Assert.All(clip.Frames, f => Assert.Equal(Bytes((int)f.Timestamp.TotalSeconds), f.Jpeg.ToArray()));
    }

    [Fact]
    public void KeepsOnlyItsLength()
    {
        using var buffer = new FrameBuffer(TimeSpan.FromSeconds(5));
        for (var i = 0; i < 100; i++) Add(buffer, i);

        Assert.Equal([94, 95, 96, 97, 98, 99], Seconds(buffer, 0, 1000));
        Assert.Empty(Seconds(buffer, 0, 90)); // long gone
        Assert.Empty(Seconds(buffer, 100, 200)); // not here yet
    }

    [Fact]
    public void AClipOutlivesTheBuffer()
    {
        var buffer = new FrameBuffer(TimeSpan.FromSeconds(5));
        for (var i = 0; i < 6; i++) Add(buffer, i);
        using var clip = buffer.Take(TimeSpan.Zero, TimeSpan.FromSeconds(5));
        using var same = buffer.Take(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5)); // two goals close together

        for (var i = 6; i < 200; i++) Add(buffer, i); // would write over arrays given back too early
        same.Dispose();
        same.Dispose();
        for (var i = 200; i < 400; i++) Add(buffer, i);
        buffer.Dispose();
        Add(buffer, 400);

        Assert.Equal(0, same.Count);
        Assert.Equal(6, clip.Count);
        Assert.All(clip.Frames, f => Assert.Equal(Bytes((int)f.Timestamp.TotalSeconds), f.Jpeg.ToArray()));
        Assert.Empty(Seconds(buffer, 0, 1000));
    }

    [Fact]
    public void LeavesOutFramesWithoutAJpeg()
    {
        using var buffer = new FrameBuffer(TimeSpan.FromSeconds(5));
        using var frame = new VideoFrame(0, TimeSpan.Zero, new Mat());

        buffer.Add(frame);

        Assert.Empty(Seconds(buffer, 0, 10));
    }

    [Fact]
    public async Task ClipsStayWholeWhileTheCameraGoesOn()
    {
        using var buffer = new FrameBuffer(TimeSpan.FromSeconds(20));
        using var stop = new CancellationTokenSource();
        var camera = Task.Run(() =>
        {
            for (var i = 0; !stop.IsCancellationRequested; i++) Add(buffer, i);
        });

        for (var n = 0; n < 500; n++)
        {
            using var clip = buffer.Take(TimeSpan.Zero, TimeSpan.MaxValue);
            foreach (var (jpeg, at) in clip.Frames) Assert.True(jpeg.Span.SequenceEqual(Bytes((int)at.TotalSeconds)));
        }

        stop.Cancel();
        await camera;
    }

    private static List<double> Seconds(FrameBuffer buffer, double from, double to)
    {
        using var clip = buffer.Take(TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to));
        return [.. clip.Frames.Select(f => f.Timestamp.TotalSeconds)];
    }

    /// <summary>One frame a second; the buffer never looks into the JPEG, so any bytes will do.</summary>
    private static void Add(FrameBuffer buffer, int second)
    {
        var bytes = Bytes(second);
        using var frame = new VideoFrame(second, TimeSpan.FromSeconds(second), new Mat(),
            Jpeg: Mat.FromPixelData(1, bytes.Length, MatType.CV_8UC1, bytes).Clone());
        buffer.Add(frame);
    }

    /// <summary>Of a different length and content every second.</summary>
    private static byte[] Bytes(int second) => [.. Enumerable.Range(0, 200 + second % 50).Select(i => (byte)(second * 7 + i))];
}
