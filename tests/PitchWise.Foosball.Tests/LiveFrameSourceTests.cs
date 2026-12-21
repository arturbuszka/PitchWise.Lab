using OpenCvSharp;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

public sealed class LiveFrameSourceTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public void TakesEveryNthFrameWithItsIndexAndTime()
    {
        var camera = new FakeCamera(count: 20);
        using var live = new LiveFrameSource(camera, stride: 4, queueLength: 100, gapPeriods: 1.5);

        var frames = live.ReadFrames().ToList();

        Assert.Equal([0L, 4, 8, 12, 16], frames.Select(f => f.Index));
        Assert.Equal(frames.Select(f => TimeSpan.FromMilliseconds(f.Index * 8)), frames.Select(f => f.Timestamp));
        Assert.Equal((20L, 5L, 0L), (live.Received, live.Taken, live.Dropped));
        Assert.Equal(120, live.Fps);
        Assert.Null(live.FrameCount);
        frames.ForEach(f => f.Dispose());
    }

    [Fact]
    public void OnFrameGetsAlsoTheFramesTheStrideLeavesOut()
    {
        var seen = new List<long>();
        using var live = new LiveFrameSource(new FakeCamera(count: 10), stride: 4, queueLength: 1, gapPeriods: 1.5)
        {
            OnFrame = f =>
            {
                Assert.False(f.Image.IsDisposed);
                seen.Add(f.Index);
            },
        };

        live.ReadFrames().ToList().ForEach(f => f.Dispose());

        Assert.Equal(Enumerable.Range(0, 10).Select(i => (long)i), seen);
    }

    [Fact]
    public void ReportsFramesTheCameraLostDecodingAndArrival()
    {
        // Frames 130 and 131 never come: a gap of 3 periods at 1.05 s. Captured 5 ms before the camera thread gets them.
        var camera = new FakeCamera(count: 300, skip: i => i is 130 or 131, decodeMs: 3,
            capturedAt: _ => VideoFrame.MonotonicNow - TimeSpan.FromMilliseconds(5));
        using var live = new LiveFrameSource(camera, stride: 1, queueLength: 1000, gapPeriods: 1.5);

        live.ReadFrames().ToList().ForEach(f => f.Dispose());
        var report = live.CameraReport();

        Assert.Equal((298L, 2L), (report.Frames, report.Dropped));
        Assert.Equal(new Dictionary<int, long> { [1] = 2 }, report.DroppedAt);
        Assert.Equal(new Spread(3, 3, 3), report.Decode);
        Assert.InRange(report.Arrival!.P50, 5, 50);
    }

    [Fact]
    public void WithoutMeasuresTheReportHasNoSpreads()
    {
        using var live = new LiveFrameSource(new FakeCamera(count: 3), stride: 1, queueLength: 10, gapPeriods: 1.5);

        live.ReadFrames().ToList().ForEach(f => f.Dispose());

        var report = live.CameraReport();
        Assert.Equal((3L, 0L, (Spread?)null, (Spread?)null), (report.Frames, report.Dropped, report.Decode, report.Arrival));
        Assert.Empty(report.DroppedAt);
    }

    [Fact]
    public void KeepsTheCameraCaptureTimeAndStampsArrivalWhenThereIsNone()
    {
        using var stamped = new LiveFrameSource(new FakeCamera(count: 3, capturedAt: i => TimeSpan.FromSeconds(100 + i)), 1, 10, gapPeriods: 1.5);
        using var unstamped = new LiveFrameSource(new FakeCamera(count: 3), 1, 10, gapPeriods: 1.5);

        var fromCamera = stamped.ReadFrames().ToList();
        var before = VideoFrame.MonotonicNow;
        var arrived = unstamped.ReadFrames().ToList();
        var after = VideoFrame.MonotonicNow;

        Assert.Equal([100.0, 101, 102], fromCamera.Select(f => f.CapturedAt!.Value.TotalSeconds));
        Assert.All(arrived, f => Assert.InRange(f.CapturedAt!.Value, before, after));
        fromCamera.Concat(arrived).ToList().ForEach(f => f.Dispose());
    }

    [Fact]
    public void ASlowReaderGetsTheNewestFramesAndTheOldestAreDropped()
    {
        var camera = new FakeCamera(count: 100);
        using var live = new LiveFrameSource(camera, stride: 1, queueLength: 3, gapPeriods: 1.5);
        using var frames = live.ReadFrames().GetEnumerator();

        // The first frame starts the camera; which one it is depends on the threads.
        Assert.True(frames.MoveNext());
        var read = new List<long> { frames.Current.Index };
        frames.Current.Dispose();
        Assert.True(SpinWait.SpinUntil(() => live.Taken == 100, Timeout));
        while (frames.MoveNext())
        {
            read.Add(frames.Current.Index);
            frames.Current.Dispose();
        }

        Assert.Equal([97L, 98, 99], read.TakeLast(3));
        Assert.Equal(100 - read.Count, live.Dropped);
        Assert.All(camera.Made, m => Assert.True(m.IsDisposed));
    }

    [Fact]
    public void ACameraErrorComesAfterTheFramesBeforeIt()
    {
        var camera = new FakeCamera(count: 5, failure: new IOException("unplugged"));
        using var live = new LiveFrameSource(camera, stride: 1, queueLength: 100, gapPeriods: 1.5);
        var indices = new List<long>();

        var error = Assert.Throws<IOException>(() =>
        {
            foreach (var frame in live.ReadFrames())
            {
                indices.Add(frame.Index);
                frame.Dispose();
            }
        });

        Assert.Equal("unplugged", error.Message);
        Assert.Equal([0L, 1, 2, 3, 4], indices);
    }

    [Fact]
    public async Task DisposeEndsAWaitingReaderAndGivesBackEverything()
    {
        var camera = new FakeCamera(count: -1, interval: TimeSpan.FromMilliseconds(1));
        var live = new LiveFrameSource(camera, stride: 2, queueLength: 2, gapPeriods: 1.5);
        var read = 0;
        var reader = Task.Run(() =>
        {
            foreach (var frame in live.ReadFrames())
            {
                read++;
                frame.Dispose();
                Thread.Sleep(5); // slower than the camera, so frames wait and get dropped
            }
        });
        Assert.True(SpinWait.SpinUntil(() => read >= 5, Timeout));

        live.Dispose();

        await reader.WaitAsync(Timeout);
        Assert.True(camera.Disposed);
        Assert.True(live.Dropped > 0);
        Assert.All(camera.Made, m => Assert.True(m.IsDisposed));
    }

    [Fact]
    public async Task StopGivesTheQueuedFramesAndEndsWithoutAnError()
    {
        var camera = new FakeCamera(count: -1, interval: TimeSpan.FromMilliseconds(1));
        using var live = new LiveFrameSource(camera, stride: 1, queueLength: 3, gapPeriods: 1.5);
        using var frames = live.ReadFrames().GetEnumerator();
        Assert.True(SpinWait.SpinUntil(() => live.Dropped > 0, Timeout)); // the queue is full

        live.Stop();

        var left = 0;
        await Task.Run(() =>
        {
            while (frames.MoveNext())
            {
                frames.Current.Dispose();
                left++;
            }
        }).WaitAsync(Timeout);
        Assert.Equal(3, left);
    }

    [Fact]
    public async Task StopFromTheReaderEndsACameraThatFailsLater()
    {
        using var release = new ManualResetEventSlim();
        var camera = new FakeCamera(count: 1, failure: new IOException("unplugged"), beforeEnd: release.Wait);
        using var live = new LiveFrameSource(camera, stride: 1, queueLength: 1, gapPeriods: 1.5);

        await Task.Run(() =>
        {
            foreach (var frame in live.ReadFrames())
            {
                frame.Dispose();
                live.Stop(); // the camera still hangs in its next read
            }
        }).WaitAsync(Timeout);
        release.Set();
    }

    [Fact]
    public void ReadsOnlyOnce()
    {
        using var live = new LiveFrameSource(new FakeCamera(count: 1), stride: 1, queueLength: 1, gapPeriods: 1.5);
        live.ReadFrames().ToList().ForEach(f => f.Dispose());

        Assert.Throws<InvalidOperationException>(() => live.ReadFrames());
    }

    [Fact]
    public void RejectsAGapOfAPeriodOrLess()
    {
        using var camera = new FakeCamera(count: 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => new LiveFrameSource(camera, 1, 1, gapPeriods: 1));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void RejectsAStrideOrQueueBelowOne(int stride, int queueLength)
    {
        using var camera = new FakeCamera(count: 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => new LiveFrameSource(camera, stride, queueLength, gapPeriods: 1.5));
    }

    /// <summary>
    /// A 120 fps camera of tiny frames: <paramref name="count"/> frames (-1: no end), then <paramref name="failure"/> if set.
    /// Frames carry the capture time <paramref name="capturedAt"/> gives for their index, none without it.
    /// </summary>
    private sealed class FakeCamera(int count, TimeSpan interval = default, Exception? failure = null,
        Func<long, TimeSpan>? capturedAt = null, Action? beforeEnd = null, Func<long, bool>? skip = null,
        double? decodeMs = null) : IFrameSource
    {
        private readonly List<Mat> _made = [];

        public double Fps => 120;
        public int Width => 2;
        public int Height => 2;
        public long? FrameCount => null;
        public bool Disposed { get; private set; }

        public IReadOnlyList<Mat> Made
        {
            get { lock (_made) return [.. _made]; }
        }

        public IEnumerable<VideoFrame> ReadFrames()
        {
            for (long i = 0; count < 0 || i < count; i++)
            {
                if (skip?.Invoke(i) == true) continue;
                if (interval > TimeSpan.Zero) Thread.Sleep(interval);
                var image = new Mat(2, 2, MatType.CV_8UC1);
                lock (_made) _made.Add(image);
                yield return new VideoFrame(i, TimeSpan.FromMilliseconds(i * 8), image, capturedAt?.Invoke(i), DecodeMs: decodeMs);
            }
            beforeEnd?.Invoke();
            if (failure is not null) throw failure;
        }

        public void Dispose() => Disposed = true;
    }
}
