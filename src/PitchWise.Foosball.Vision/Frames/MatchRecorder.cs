using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PitchWise.Foosball.Vision.Frames;

/// <param name="Frames">Frames in the recording, with the repeated ones.</param>
/// <param name="Repeated">Places filled with the frame before, where the camera or the queue lost one.</param>
/// <param name="Skipped">Frames left out because the camera's clock runs ahead of the recording's frame rate.</param>
/// <param name="Dropped">Frames lost because writing was behind; their places are among <paramref name="Repeated"/>.</param>
/// <param name="Error">Why the recording is not complete; null when it is.</param>
public sealed record RecordingReport(long Frames, long Repeated, long Skipped, long Dropped, string? Error);

/// <summary>
/// Records a match as the camera's own JPEGs, through an ffmpeg process that only puts them in a container:
/// encoding them again takes OpenCV about 25 ms a frame, three times what 120 fps allows.
/// </summary>
/// <remarks>
/// Writes on its own thread, so a slow disk never holds up the camera, and a failure only ends the recording, never
/// the match: see <see cref="Error"/>. ffmpeg runs in a session of its own (<c>setsid</c>), or Ctrl+C in the terminal
/// would reach it too and cut the recording before the match is over.
/// </remarks>
public sealed class MatchRecorder : IDisposable
{
    private static readonly TimeSpan FinishTimeout = TimeSpan.FromSeconds(30);

    private readonly RecordingClock _clock;
    private readonly int _queueLength;
    private readonly Queue<Picture> _queue = new();
    private readonly object _lock = new();
    private readonly Process _ffmpeg;
    private readonly Task<string> _messages;
    private readonly Thread _thread;
    private bool _finishing;
    private volatile string? _error;
    private long _repeated, _skipped, _dropped;
    private RecordingReport? _report;

    private readonly record struct Picture(byte[] Buffer, int Length, TimeSpan Timestamp);

    /// <param name="path">The recording, an <c>.avi</c> that does not exist yet.</param>
    /// <param name="queueLength">Frames waiting to be written at most; beyond that new ones are dropped.</param>
    /// <param name="ffmpeg">Program name or path; tests put another one here.</param>
    /// <exception cref="FileNotFoundException">ffmpeg or setsid is not installed.</exception>
    public MatchRecorder(string path, double fps, int queueLength, string ffmpeg = "ffmpeg")
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(queueLength, 1);
        _clock = new RecordingClock(fps);
        _queueLength = queueLength;

        var rate = fps.ToString(CultureInfo.InvariantCulture);
        var start = new ProcessStartInfo(FindProgram("setsid")) { RedirectStandardInput = true, RedirectStandardError = true };
        // The rate twice: without the second one OpenCV reads the file as 600 fps and seeks to the wrong frames.
        foreach (var argument in (string[])["--wait", FindProgram(ffmpeg), "-hide_banner", "-loglevel", "error", "-nostdin",
                     "-f", "mjpeg", "-framerate", rate, "-i", "pipe:0", "-c", "copy", "-r", rate, "-n", path])
            start.ArgumentList.Add(argument);
        _ffmpeg = Process.Start(start) ?? throw new IOException($"Could not start {ffmpeg}");
        _messages = _ffmpeg.StandardError.ReadToEndAsync();
        _thread = new Thread(Write) { IsBackground = true, Name = "MatchRecorder" };
        _thread.Start();
    }

    /// <summary>Set once the recording has failed; later frames are ignored.</summary>
    public string? Error => _error;

    /// <summary>Frames lost so far because writing was behind.</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>The full path of a program, so that a missing one is known before the match starts.</summary>
    /// <exception cref="FileNotFoundException">It is neither a file nor in <c>PATH</c>.</exception>
    public static string FindProgram(string name) =>
        (name.Contains('/') ? [name] : (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Select(dir => Path.Combine(dir, name)))
        .FirstOrDefault(File.Exists)
        ?? throw new FileNotFoundException($"{name} is not installed, and recording a match or its goals needs it", name);

    /// <summary>Queues a copy of the frame's JPEG and returns at once. The frame stays the caller's. Frames in order, from one thread.</summary>
    public void Add(VideoFrame frame)
    {
        if (_error is not null) return;
        if (frame.Jpeg is not { } jpeg)
        {
            _error = "the camera does not give JPEG frames";
            return;
        }
        lock (_lock)
        {
            if (_finishing) return;
            if (_queue.Count >= _queueLength)
            {
                Interlocked.Increment(ref _dropped); // the clock sees the gap and repeats the frame before
                return;
            }
            var length = checked((int)(jpeg.Total() * jpeg.ElemSize()));
            var buffer = ArrayPool<byte>.Shared.Rent(length);
            Marshal.Copy(jpeg.Data, buffer, 0, length);
            _queue.Enqueue(new Picture(buffer, length, frame.Timestamp));
            Monitor.Pulse(_lock);
        }
    }

    private void Write()
    {
        Picture? last = null;
        try
        {
            var output = _ffmpeg.StandardInput.BaseStream;
            while (Next() is { } picture)
            {
                if (!_clock.Place(picture.Timestamp, out var missing))
                {
                    _skipped++;
                    ArrayPool<byte>.Shared.Return(picture.Buffer);
                    continue;
                }
                var filler = last ?? picture; // before the first frame there is only itself
                for (var i = 0L; i < missing; i++) output.Write(filler.Buffer, 0, filler.Length);
                _repeated += missing;
                output.Write(picture.Buffer, 0, picture.Length);
                if (last is { } old) ArrayPool<byte>.Shared.Return(old.Buffer);
                last = picture;
            }
            output.Close(); // ffmpeg writes the index and ends
        }
        catch (Exception e)
        {
            // Which error a dead ffmpeg gives depends on how .NET made the pipe, and its text alone misleads.
            _error ??= $"ffmpeg stopped taking frames ({e.Message})";
        }
    }

    /// <summary>Waits for a frame; null when finishing and none is left, or after a failure.</summary>
    private Picture? Next()
    {
        lock (_lock)
        {
            while (_queue.Count == 0 && !_finishing) Monitor.Wait(_lock);
            return _queue.Count > 0 ? _queue.Dequeue() : null;
        }
    }

    /// <summary>Writes the frames still queued and closes the file. Never throws for a failed recording: see the report.</summary>
    public RecordingReport Finish()
    {
        if (_report is not null) return _report;
        lock (_lock)
        {
            _finishing = true;
            Monitor.PulseAll(_lock);
        }
        if (!_thread.Join(FinishTimeout) || !_ffmpeg.WaitForExit(FinishTimeout))
        {
            _error ??= "ffmpeg did not finish writing in time";
            _ffmpeg.Kill(entireProcessTree: true); // also frees the thread, if it waits for ffmpeg to read
            _thread.Join();
            _ffmpeg.WaitForExit();
        }
        // What ffmpeg says is the reason; ours is then only a broken pipe.
        var message = _messages.GetAwaiter().GetResult().Trim();
        if (_ffmpeg.ExitCode != 0)
            _error = $"ffmpeg ended with code {_ffmpeg.ExitCode}: {(message.Length > 0 ? message : _error)}";
        return _report = new RecordingReport(_clock.Length, _repeated, _skipped, Dropped, _error);
    }

    /// <summary>Finishes the recording if <see cref="Finish"/> has not.</summary>
    public void Dispose()
    {
        Finish();
        _ffmpeg.Dispose();
    }
}
