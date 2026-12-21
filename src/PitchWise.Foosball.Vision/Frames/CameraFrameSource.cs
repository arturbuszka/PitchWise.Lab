using System.Diagnostics;
using OpenCvSharp;

namespace PitchWise.Foosball.Vision.Frames;

/// <summary>Live frames from a USB camera through V4L2 (Linux), set up from <see cref="CameraOptions"/>.</summary>
public sealed class CameraFrameSource : IFrameSource
{
    private readonly VideoCapture _capture;
    private readonly List<string> _mismatches = [];
    private readonly bool _jpeg;

    /// <exception cref="IOException">The camera is not connected or cannot be opened.</exception>
    public CameraFrameSource(CameraOptions options)
    {
        Device = options.ResolveDevice();
        _capture = new VideoCapture(Device, VideoCaptureAPIs.V4L2);
        if (!_capture.IsOpened())
        {
            _capture.Dispose();
            throw new IOException($"Could not open camera {Device}");
        }

        // The format first: which sizes and rates exist depends on it.
        Request(VideoCaptureProperties.FourCC, OpenCvSharp.FourCC.FromString(options.FourCC), "fourcc");
        // Width and height are checked only once both are set: on its own, the width meets the old height, and
        // the camera swaps a size it does not have for one it has.
        Request(VideoCaptureProperties.FrameWidth, options.Width, "width", check: false);
        Request(VideoCaptureProperties.FrameHeight, options.Height, "height", check: false);
        Check(VideoCaptureProperties.FrameWidth, options.Width, "width");
        Check(VideoCaptureProperties.FrameHeight, options.Height, "height");
        Request(VideoCaptureProperties.Fps, options.Fps, "fps");
        Request(VideoCaptureProperties.BufferSize, options.BufferCount, "bufferCount");
        if (options.Exposure is { } exposure)
        {
            Request(VideoCaptureProperties.AutoExposure, 1, "manual exposure"); // V4L2: 1 = manual
            Request(VideoCaptureProperties.Exposure, exposure, "exposure");
        }
        if (options.Gain is { } gain) Request(VideoCaptureProperties.Gain, gain, "gain");
        if (options.Focus is { } focus)
        {
            Request(VideoCaptureProperties.AutoFocus, 0, "autofocus off");
            Request(VideoCaptureProperties.Focus, focus, "focus");
        }

        // The raw JPEG instead of OpenCV's picture: it is decoded here, the same way, and kept for the recording.
        _jpeg = options.FourCC == "MJPG";
        if (_jpeg) Request(VideoCaptureProperties.ConvertRgb, 0, "raw JPEG");

        Fps = _capture.Fps;
        Width = _capture.FrameWidth;
        Height = _capture.FrameHeight;
    }

    /// <summary>The device path it was opened from.</summary>
    public string Device { get; }

    /// <summary>What the camera actually uses, which is not always what was asked for.</summary>
    public double Fps { get; }
    public int Width { get; }
    public int Height { get; }
    public long? FrameCount => null;

    /// <summary>Settings the camera refused or changed, one line each; empty when it took them all.</summary>
    public IReadOnlyList<string> Mismatches => _mismatches;

    /// <summary>
    /// Frames until disposed. The timestamp is when the driver captured the frame, from the first frame on,
    /// so a frame the reader picks up late keeps its true time and frames the driver dropped leave a gap.
    /// <see cref="VideoFrame.CapturedAt"/> is the same driver time, unshifted, on the monotonic clock.
    /// In MJPG, frames carry <see cref="VideoFrame.Jpeg"/>.
    /// </summary>
    /// <exception cref="IOException">The camera stopped giving frames (OpenCV gives up after about 10 s), e.g. unplugged.</exception>
    public IEnumerable<VideoFrame> ReadFrames()
    {
        double? origin = null;
        for (long index = 0; ; index++)
        {
            var read = new Mat();
            if (!_capture.Read(read) || read.Empty())
            {
                read.Dispose();
                throw new IOException($"Camera {Device} stopped giving frames after {index}");
            }
            // Driver time in ms on CLOCK_MONOTONIC; a driver without timestamps gives 0, then the read time stands in.
            var driver = _capture.Get(VideoCaptureProperties.PosMsec);
            var now = driver > 0 ? driver : VideoFrame.MonotonicNow.TotalMilliseconds;
            origin ??= now;
            var decoding = Stopwatch.GetTimestamp();
            var image = _jpeg ? Cv2.ImDecode(read, ImreadModes.Color) : read;
            double? decodeMs = _jpeg ? Stopwatch.GetElapsedTime(decoding).TotalMilliseconds : null;
            if (image.Empty())
            {
                image.Dispose();
                read.Dispose();
                throw new IOException($"Camera {Device}: frame {index} is not a readable JPEG");
            }
            yield return new VideoFrame(index, TimeSpan.FromMilliseconds(now - origin.Value), image,
                TimeSpan.FromMilliseconds(now), _jpeg ? read : null, decodeMs);
        }
    }

    private void Request(VideoCaptureProperties property, double value, string name, bool check = true)
    {
        if (!_capture.Set(property, value))
            _mismatches.Add($"{name}: camera refused {value}");
        else if (check)
            Check(property, value, name);
    }

    private void Check(VideoCaptureProperties property, double value, string name)
    {
        var actual = _capture.Get(property);
        if (Math.Abs(actual - value) > 0.5)
            _mismatches.Add($"{name}: asked {value}, camera uses {actual}");
    }

    public void Dispose() => _capture.Dispose();
}
