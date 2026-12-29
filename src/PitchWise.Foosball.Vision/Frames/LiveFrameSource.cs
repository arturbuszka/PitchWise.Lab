using System.Runtime.ExceptionServices;

namespace PitchWise.Foosball.Vision.Frames;

/// <summary>
/// Puts a live source, a camera, on its own thread, so the analysis always gets the newest frames: the
/// camera keeps running at its own rate, and when the analysis falls behind, the oldest waiting frames are
/// dropped and counted, never the new ones (step 6.2a, <c>docs/foosball/live.md</c>).
/// </summary>
/// <remarks>
/// Frames keep the index and time the camera gave them, so with every <paramref name="stride"/>-th frame
/// taken here, <c>FoosballAnalysis.Run</c> called with the same stride lets all of them through and writes
/// the camera's fps and the stride, as for a recording. Dropped frames leave a gap in the indices.
/// A frame without <see cref="VideoFrame.CapturedAt"/> gets the time it arrived here.
/// </remarks>
public sealed class LiveFrameSource : IFrameSource
{
    private readonly IFrameSource _inner;
    private readonly int _stride;
    private readonly int _queueLength;
    private readonly Queue<VideoFrame> _queue = new();
    private readonly object _lock = new();
    private Thread? _thread;
    private volatile bool _stopping;
    private bool _finished;
    private Exception? _error;
    private long _received, _taken, _dropped;
    private readonly double _gapPeriods;
    // Camera statistics: written by the camera thread, read by CameraReport from any.
    private readonly object _statsLock = new();
    private readonly List<double> _decodeMs = [], _arrivalMs = [];
    private readonly SortedDictionary<int, long> _cameraDroppedAt = [];
    private long _cameraDropped;
    private TimeSpan? _lastTimestamp;

    /// <param name="inner">The camera. This source owns it and disposes it.</param>
    /// <param name="stride">Take every Nth frame of <paramref name="inner"/>, by its index.</param>
    /// <param name="queueLength">Frames waiting for the analysis at most; beyond that the oldest is dropped.</param>
    /// <param name="gapPeriods">A gap between camera timestamps longer than this many frame periods holds frames the
    /// camera lost: <c>gapPeriods</c> in the <c>stability</c> section of <c>camera.json</c>.</param>
    public LiveFrameSource(IFrameSource inner, int stride, int queueLength, double gapPeriods)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(gapPeriods, 1);
        _gapPeriods = gapPeriods;
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(queueLength, 1);
        _inner = inner;
        _stride = stride;
        _queueLength = queueLength;
    }

    /// <summary>The camera's rate, not divided by the stride; the analysis divides it.</summary>
    public double Fps => _inner.Fps;
    public int Width => _inner.Width;
    public int Height => _inner.Height;
    public long? FrameCount => null;

    /// <summary>
    /// Gets every frame of the camera, also those the stride leaves out, for the recording of the match. Called on the
    /// camera thread, so it must be quick and must not throw; the frame is only valid during the call. Set before <see cref="ReadFrames"/>.
    /// </summary>
    public Action<VideoFrame>? OnFrame { get; set; }

    /// <summary>Frames the camera gave.</summary>
    public long Received => Interlocked.Read(ref _received);

    /// <summary>Frames taken by the stride, queued for the analysis.</summary>
    public long Taken => Interlocked.Read(ref _taken);

    /// <summary>Taken frames dropped because the analysis was behind.</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>How the camera kept up so far; any time, also while it runs.</summary>
    public CameraReport CameraReport()
    {
        lock (_statsLock)
            return new CameraReport(Received, _cameraDropped, new SortedDictionary<int, long>(_cameraDroppedAt),
                Spread.Of([.. _decodeMs]), Spread.Of([.. _arrivalMs]));
    }

    /// <summary>
    /// Starts reading the camera and gives its frames until it ends, or until <see cref="Stop"/> or <see cref="Dispose"/>. An error
    /// of the camera, e.g. unplugged, is thrown here once the frames before it are given. Only one reader.
    /// </summary>
    public IEnumerable<VideoFrame> ReadFrames()
    {
        lock (_lock)
        {
            if (_thread is not null) throw new InvalidOperationException("ReadFrames can be called only once");
            _thread = new Thread(Capture) { IsBackground = true, Name = "LiveFrameSource" };
            _thread.Start();
        }
        return Take();
    }

    private IEnumerable<VideoFrame> Take()
    {
        while (true)
        {
            VideoFrame frame;
            lock (_lock)
            {
                while (_queue.Count == 0 && !_finished) Monitor.Wait(_lock);
                if (_queue.Count == 0)
                {
                    if (_error is not null && !_stopping) ExceptionDispatchInfo.Throw(_error);
                    yield break;
                }
                frame = _queue.Dequeue();
            }
            yield return frame;
        }
    }

    /// <summary>The camera thread: reads every frame, keeps those of the stride, drops the oldest when full.</summary>
    private void Capture()
    {
        try
        {
            foreach (var given in _inner.ReadFrames())
            {
                Measure(given);
                var frame = given.CapturedAt is null ? given with { CapturedAt = VideoFrame.MonotonicNow } : given;
                Interlocked.Increment(ref _received);
                if (_stopping)
                {
                    frame.Dispose();
                    break;
                }
                OnFrame?.Invoke(frame);
                if (frame.Index % _stride != 0)
                {
                    frame.Dispose();
                    continue;
                }
                lock (_lock)
                {
                    if (_finished) // stopped since the check above
                    {
                        frame.Dispose();
                        break;
                    }
                    if (_queue.Count >= _queueLength)
                    {
                        _queue.Dequeue().Dispose();
                        Interlocked.Increment(ref _dropped);
                    }
                    _queue.Enqueue(frame);
                    Interlocked.Increment(ref _taken);
                    Monitor.Pulse(_lock);
                }
            }
        }
        catch (Exception e)
        {
            _error = e;
        }
        finally
        {
            lock (_lock)
            {
                _finished = true;
                Monitor.PulseAll(_lock);
            }
        }
    }

    private void Measure(VideoFrame frame)
    {
        var now = VideoFrame.MonotonicNow;
        lock (_statsLock)
        {
            if (frame.DecodeMs is { } decode) _decodeMs.Add(decode);
            if (frame.CapturedAt is { } at) _arrivalMs.Add((now - at).TotalMilliseconds);
            if (_lastTimestamp is { } last)
            {
                var periods = (frame.Timestamp - last).TotalSeconds * Fps;
                if (periods > _gapPeriods)
                {
                    var lost = Math.Max(1, (long)Math.Round(periods) - 1);
                    _cameraDropped += lost;
                    var second = (int)frame.Timestamp.TotalSeconds;
                    _cameraDroppedAt[second] = _cameraDroppedAt.GetValueOrDefault(second) + lost;
                }
            }
            _lastTimestamp = frame.Timestamp;
        }
    }

    /// <summary>
    /// Ends the stream as if the camera had: <see cref="ReadFrames"/> gives the frames already queued, then ends
    /// without an error. Does not wait for the camera, so it may be called from any thread, also the one analysing.
    /// </summary>
    public void Stop()
    {
        _stopping = true;
        lock (_lock)
        {
            _finished = true;
            Monitor.PulseAll(_lock);
        }
    }

    /// <summary>
    /// Stops the camera thread, ends a waiting <see cref="ReadFrames"/> and gives back the queued frames.
    /// Waits for the camera's next frame, or for its read to fail, before disposing it.
    /// </summary>
    public void Dispose()
    {
        Stop();
        _thread?.Join();
        lock (_lock)
            while (_queue.Count > 0) _queue.Dequeue().Dispose();
        _inner.Dispose();
    }
}
