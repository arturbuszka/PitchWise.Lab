using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace PitchWise.Foosball.Vision.Frames;

/// <param name="Before">Shown before the moment asked for.</param>
/// <param name="After">Shown after it.</param>
/// <param name="Encoder">Name of an ffmpeg video encoder, e.g. <c>libopenh264</c>.</param>
public sealed record ClipOptions(TimeSpan Before, TimeSpan After, string Encoder, int BitrateKbps);

/// <param name="At">The moment asked for, as match time like <paramref name="From"/> and <paramref name="To"/>.</param>
/// <param name="From">First frame of the clip.</param>
/// <param name="To">Last frame of the clip; earlier than asked for when the match ended first.</param>
/// <param name="Error">Why there is no clip; null when there is.</param>
public sealed record ClipReport(string Path, TimeSpan At, TimeSpan From, TimeSpan To, string? Error);

/// <summary>
/// Cuts short MP4 clips out of a running match: keeps the camera's last seconds (<see cref="FrameBuffer"/>) and, once the
/// seconds after the moment have come too, encodes them with ffmpeg.
/// </summary>
/// <remarks>
/// Encodes one clip at a time, on its own thread and with ffmpeg at low priority: the analysis of the match goes first. A clip
/// that fails is only a missing clip, see <see cref="ClipReport.Error"/>. ffmpeg runs in a session of its own for the reason
/// given at <see cref="MatchRecorder"/>.
/// </remarks>
public sealed class ClipWriter : IDisposable
{
    /// <summary>A goal is declared a little after it happened, and the clip still has to begin before it.</summary>
    private static readonly TimeSpan Late = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    private readonly double _fps;
    private readonly ClipOptions _options;
    private readonly TimeSpan _timeout;
    private readonly string _setsid, _nice, _ffmpeg;
    private readonly FrameBuffer _buffer;
    private readonly object _lock = new();
    private readonly List<(string Path, TimeSpan At)> _waiting = []; // for the seconds after the moment
    private readonly BlockingCollection<(string Path, TimeSpan At, FrameClip Clip)> _taken = [];
    private readonly List<ClipReport> _reports = [];
    private readonly Thread _thread;
    private bool _finished;

    /// <param name="ffmpeg">Program name or path; tests put another one here.</param>
    /// <param name="timeout">An ffmpeg that takes longer for one clip is ended; 60 s by default.</param>
    /// <exception cref="FileNotFoundException">ffmpeg, setsid or nice is not installed.</exception>
    public ClipWriter(double fps, ClipOptions options, string ffmpeg = "ffmpeg", TimeSpan? timeout = null)
    {
        (_fps, _options, _timeout) = (fps, options, timeout ?? DefaultTimeout);
        (_setsid, _nice, _ffmpeg) = (MatchRecorder.FindProgram("setsid"), MatchRecorder.FindProgram("nice"), MatchRecorder.FindProgram(ffmpeg));
        _buffer = new FrameBuffer(options.Before + options.After + Late);
        _thread = new Thread(EncodeAll) { IsBackground = true, Name = "ClipWriter" };
        _thread.Start();
    }

    /// <summary>
    /// Gets each report at once, when its file is complete, while the match may still be running. Called on the encoding
    /// thread, so it must not throw. Set it before the first <see cref="Request"/>.
    /// </summary>
    public Action<ClipReport>? OnReady { get; set; }

    /// <summary>Every camera frame, in order, from one thread. Copies the JPEG and returns at once.</summary>
    public void Add(VideoFrame frame)
    {
        _buffer.Add(frame);
        lock (_lock) TakeUntil(frame.Timestamp);
    }

    /// <summary>Asks for a clip of the time around <paramref name="at"/>. Returns at once; any thread.</summary>
    /// <param name="path">The <c>.mp4</c> to write; its folder is made when missing. It appears only when complete; one already there is replaced.</param>
    public void Request(string path, TimeSpan at)
    {
        lock (_lock)
            if (!_finished) _waiting.Add((path, at));
    }

    /// <summary>Takes the clips whose last second has come. Now rather than when ffmpeg is free: by then the buffer has moved on.</summary>
    private void TakeUntil(TimeSpan now)
    {
        for (var i = 0; i < _waiting.Count;)
        {
            var (path, at) = _waiting[i];
            if (now < at + _options.After)
            {
                i++;
                continue;
            }
            _waiting.RemoveAt(i);
            _taken.Add((path, at, _buffer.Take(at - _options.Before, at + _options.After)));
        }
    }

    /// <summary>The match is over: clips still waiting end with its last frame. Waits until all are encoded.</summary>
    /// <returns>All clips asked for, in the order they were encoded.</returns>
    public IReadOnlyList<ClipReport> Finish()
    {
        lock (_lock)
        {
            if (!_finished)
            {
                TakeUntil(TimeSpan.MaxValue);
                _finished = true;
                _taken.CompleteAdding();
            }
        }
        _thread.Join();
        return _reports;
    }

    private void EncodeAll()
    {
        foreach (var (path, at, clip) in _taken.GetConsumingEnumerable())
            using (clip)
            {
                var (from, to) = clip.Count == 0 ? (at, at) : (clip.Frames.First().Timestamp, clip.Frames.Last().Timestamp);
                string? error;
                try
                {
                    error = clip.Count == 0 ? "there are no JPEG frames of that time" : Encode(clip, path);
                }
                catch (Exception e) // on this thread it would end the program, and the match with it
                {
                    error = e.Message;
                }
                var report = new ClipReport(path, at, from, to, error);
                _reports.Add(report);
                OnReady?.Invoke(report);
            }
    }

    /// <returns>What went wrong, or null.</returns>
    private string? Encode(FrameClip clip, string path)
    {
        var part = path + ".part";
        var rate = _fps.ToString(CultureInfo.InvariantCulture);
        var start = new ProcessStartInfo(_setsid) { RedirectStandardInput = true, RedirectStandardError = true };
        // yuv420p and faststart: what browsers need to play it, and to start before all of it is loaded.
        foreach (var argument in (string[])["--wait", _nice, "-n", "10", _ffmpeg, "-hide_banner", "-loglevel", "error", "-nostdin",
                     "-f", "mjpeg", "-framerate", rate, "-i", "pipe:0", "-threads", "2", "-c:v", _options.Encoder,
                     "-b:v", $"{_options.BitrateKbps}k", "-pix_fmt", "yuv420p", "-movflags", "+faststart", "-f", "mp4", "-y", part])
            start.ArgumentList.Add(argument);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        try
        {
            using var ffmpeg = Process.Start(start) ?? throw new IOException("Could not start ffmpeg");
            var messages = ffmpeg.StandardError.ReadToEndAsync();
            var late = false;
            // Also frees this thread, if it waits for ffmpeg to read.
            using (new Timer(_ => { late = true; Kill(ffmpeg); }, null, _timeout, Timeout.InfiniteTimeSpan))
            {
                try
                {
                    using var input = ffmpeg.StandardInput.BaseStream;
                    Write(clip, input);
                }
                catch (IOException)
                {
                    // ffmpeg ended early; its exit code and message say why.
                }
                ffmpeg.WaitForExit();
            }
            if (late) return $"ffmpeg did not finish in {_timeout.TotalSeconds:F0} s";
            var message = messages.GetAwaiter().GetResult().Trim();
            if (ffmpeg.ExitCode != 0) return $"ffmpeg ended with code {ffmpeg.ExitCode}: {message}";
            File.Move(part, path, overwrite: true);
            return null;
        }
        finally
        {
            File.Delete(part); // left by a failure
        }
    }

    private static void Kill(Process ffmpeg)
    {
        try
        {
            ffmpeg.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // It ended by itself just now. On the timer's thread an exception would end the program.
        }
    }

    /// <summary>At the camera's times, with lost frames filled by the one before, so slow motion runs evenly.</summary>
    private void Write(FrameClip clip, Stream output)
    {
        var clock = new RecordingClock(_fps);
        TimeSpan? start = null;
        ReadOnlyMemory<byte> last = default;
        foreach (var (jpeg, timestamp) in clip.Frames)
        {
            start ??= timestamp;
            if (!clock.Place(timestamp - start.Value, out var missing)) continue;
            for (var i = 0L; i < missing; i++) output.Write(last.Span);
            output.Write(jpeg.Span);
            last = jpeg;
        }
    }

    /// <summary>Finishes the clips if <see cref="Finish"/> has not.</summary>
    public void Dispose()
    {
        Finish();
        _buffer.Dispose();
        _taken.Dispose();
    }
}
