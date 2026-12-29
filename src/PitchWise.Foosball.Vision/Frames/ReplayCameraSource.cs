using System.Diagnostics;
using OpenCvSharp;

namespace PitchWise.Foosball.Vision.Frames;

/// <summary>
/// Plays an MJPEG recording as if it were the camera: each frame becomes available at its own time in the
/// recording, with a capture time, so a live match can be run and repeated without anyone at the table.
/// </summary>
/// <remarks>
/// Decodes as the V4L2 camera does, the raw JPEG through <c>imdecode</c>. Letting ffmpeg decode takes about twice
/// as long and does not keep up with 120 fps beside the analysis (<c>docs/foosball/live.md</c>).
/// A reader that falls behind gets its frames late, but none are lost here, unlike in a camera's driver.
/// </remarks>
public sealed class ReplayCameraSource : IFrameSource
{
    private readonly VideoCapture _capture;

    /// <exception cref="FileNotFoundException">The recording cannot be opened.</exception>
    /// <exception cref="InvalidDataException">It is not MJPEG.</exception>
    public ReplayCameraSource(string path)
    {
        _capture = new VideoCapture(path, VideoCaptureAPIs.FFMPEG);
        if (!_capture.IsOpened())
        {
            _capture.Dispose();
            throw new FileNotFoundException($"Could not open video {path}", path);
        }
        // Format -1: undecoded packets. Each one is a whole picture only in MJPEG.
        if ((int)_capture.Get(VideoCaptureProperties.FourCC) != FourCC.MJPG
            || !_capture.Set(VideoCaptureProperties.Format, -1))
        {
            _capture.Dispose();
            throw new InvalidDataException($"{path} is not an MJPEG recording, the only kind that can stand in for the camera");
        }
        Fps = _capture.Fps;
        Width = _capture.FrameWidth;
        Height = _capture.FrameHeight;
    }

    public double Fps { get; }
    public int Width { get; }
    public int Height { get; }

    /// <summary>Null, as for a camera.</summary>
    public long? FrameCount => null;

    /// <summary>
    /// Frames until the recording ends. The timestamp is the position in the recording, as from
    /// <see cref="VideoFileFrameSource"/>; <see cref="VideoFrame.CapturedAt"/> is when that moment came round.
    /// </summary>
    public IEnumerable<VideoFrame> ReadFrames()
    {
        TimeSpan? start = null;
        for (long index = 0; ; index++)
        {
            var packet = new Mat(); // the frame's own, it keeps the JPEG
            if (!_capture.Read(packet) || packet.Empty())
            {
                packet.Dispose();
                yield break;
            }
            var timestamp = TimeSpan.FromMilliseconds(_capture.Get(VideoCaptureProperties.PosMsec));
            start ??= VideoFrame.MonotonicNow - timestamp;
            var capturedAt = start.Value + timestamp;
            var wait = capturedAt - VideoFrame.MonotonicNow;
            // Sleep cuts to whole milliseconds, which would give the frame before its time.
            if (wait > TimeSpan.Zero) Thread.Sleep((int)Math.Ceiling(wait.TotalMilliseconds));

            var decoding = Stopwatch.GetTimestamp();
            var image = Cv2.ImDecode(packet, ImreadModes.Color);
            var decodeMs = Stopwatch.GetElapsedTime(decoding).TotalMilliseconds;
            if (image.Empty())
            {
                image.Dispose();
                packet.Dispose();
                throw new InvalidDataException($"Frame {index} of the recording is not a readable JPEG");
            }
            yield return new VideoFrame(index, timestamp, image, capturedAt, packet, decodeMs);
        }
    }

    public void Dispose() => _capture.Dispose();
}
