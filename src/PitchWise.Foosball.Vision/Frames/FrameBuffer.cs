using System.Buffers;
using System.Runtime.InteropServices;

namespace PitchWise.Foosball.Vision.Frames;

/// <summary>
/// The camera's last seconds in memory, as its own JPEGs, so a goal can still be shown from before it happened. A goal is
/// known only when it is over, and <c>match.avi</c> cannot be read before the match ends.
/// </summary>
/// <remarks>One thread adds; any thread may take. Taking copies nothing, so it does not hold up the camera.</remarks>
/// <param name="length">How far back from the newest frame it reaches.</param>
public sealed class FrameBuffer(TimeSpan length) : IDisposable
{
    private readonly object _lock = new();
    private readonly Queue<Picture> _pictures = new();
    private bool _disposed;

    /// <summary>Keeps a copy of the frame's JPEG; the frame stays the caller's. Frames in order. One without a JPEG is left out.</summary>
    public void Add(VideoFrame frame)
    {
        if (frame.Jpeg is not { } jpeg) return;
        var picture = new Picture(jpeg, frame.Timestamp);
        lock (_lock)
        {
            if (_disposed)
            {
                picture.Release();
                return;
            }
            _pictures.Enqueue(picture);
            while (_pictures.Peek().Timestamp < frame.Timestamp - length) _pictures.Dequeue().Release();
        }
    }

    /// <summary>The frames from <paramref name="from"/> to <paramref name="to"/>, both included, as far as they are still
    /// here. They stay valid until the clip is disposed, however far the buffer has moved on.</summary>
    public FrameClip Take(TimeSpan from, TimeSpan to)
    {
        lock (_lock)
        {
            var taken = _pictures.Where(p => p.Timestamp >= from && p.Timestamp <= to).ToList();
            foreach (var picture in taken) picture.Hold();
            return new FrameClip(taken);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            while (_pictures.TryDequeue(out var picture)) picture.Release();
        }
    }

    /// <summary>A JPEG in a pooled array, given back when neither the buffer nor any clip needs it.</summary>
    internal sealed class Picture
    {
        private readonly byte[] _buffer;
        private readonly int _length;
        private int _holders = 1; // the buffer

        public Picture(OpenCvSharp.Mat jpeg, TimeSpan timestamp)
        {
            _length = checked((int)(jpeg.Total() * jpeg.ElemSize()));
            _buffer = ArrayPool<byte>.Shared.Rent(_length);
            Marshal.Copy(jpeg.Data, _buffer, 0, _length);
            Timestamp = timestamp;
        }

        public TimeSpan Timestamp { get; }
        public ReadOnlyMemory<byte> Jpeg => _buffer.AsMemory(0, _length);

        /// <summary>Only while someone else holds it, so under the buffer's lock.</summary>
        public void Hold() => Interlocked.Increment(ref _holders);

        public void Release()
        {
            if (Interlocked.Decrement(ref _holders) == 0) ArrayPool<byte>.Shared.Return(_buffer);
        }
    }
}

/// <summary>Frames taken from a <see cref="FrameBuffer"/>, in order. Dispose it when done: until then they take up memory.</summary>
public sealed class FrameClip : IDisposable
{
    private IReadOnlyList<FrameBuffer.Picture> _pictures;

    internal FrameClip(IReadOnlyList<FrameBuffer.Picture> pictures) => _pictures = pictures;

    public int Count => _pictures.Count;

    /// <summary>Each JPEG with its time in the match. Not to be used after <see cref="Dispose"/>.</summary>
    public IEnumerable<(ReadOnlyMemory<byte> Jpeg, TimeSpan Timestamp)> Frames => _pictures.Select(p => (p.Jpeg, p.Timestamp));

    public void Dispose()
    {
        // At most once: a second release would give away an array someone else has by then.
        foreach (var picture in Interlocked.Exchange(ref _pictures, [])) picture.Release();
    }
}
