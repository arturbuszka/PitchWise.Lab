using System.Diagnostics;
using OpenCvSharp;

namespace PitchWise.Foosball.Vision.Frames;

/// <summary>One decoded frame. The image never leaves PitchWise.Foosball.Vision; downstream gets metres.</summary>
/// <param name="Index">0-based position in the stream.</param>
/// <param name="Timestamp">Presentation time of the frame in the stream, not Index / Fps: phone
/// recordings do not keep perfectly even frame spacing, and match time is the recording position.</param>
/// <param name="CapturedAt">When a live frame was captured, on <see cref="MonotonicNow"/>'s clock, to measure
/// how late the analysis is; null for a recording.</param>
/// <param name="Jpeg">The picture as the camera sent it, one row of bytes, so a match can be recorded without
/// encoding it again; null from a source that has none.</param>
/// <param name="DecodeMs">How long decoding <paramref name="Jpeg"/> into <paramref name="Image"/> took; null when not measured.</param>
public sealed record VideoFrame(long Index, TimeSpan Timestamp, Mat Image, TimeSpan? CapturedAt = null, Mat? Jpeg = null,
    double? DecodeMs = null) : IDisposable
{
    /// <summary>
    /// Now on the monotonic clock: <see cref="Stopwatch"/>'s, which on Linux is <c>CLOCK_MONOTONIC</c>, the clock
    /// V4L2 drivers stamp frames with.
    /// </summary>
    public static TimeSpan MonotonicNow => Stopwatch.GetElapsedTime(0);

    public void Dispose()
    {
        Image.Dispose();
        Jpeg?.Dispose();
    }
}
