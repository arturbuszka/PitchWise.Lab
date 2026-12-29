using OpenCvSharp;
using PitchWise.Foosball.Vision.Analysis;
using PitchWise.Foosball.Vision.Detection;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Host;

/// <param name="Video">An MJPEG recording to play instead of the camera; null is the camera.</param>
public sealed record MatchSetup(LiveOptions Live, AnalysisConfigs Configs, string Detector, string Camera, string? Video)
{
    /// <summary>Matches played from a recording go to a folder of their own, so trying things out never enters the evening's ranking.</summary>
    public string MatchesDirectory { get; } = Path.GetFullPath(Video is null
        ? Live.MatchesDirectory
        : Path.TrimEndingDirectorySeparator(Live.MatchesDirectory) + "-video");
}

/// <summary>
/// Plays matches in the background, one after another, each when <see cref="MatchControl"/> starts it. A match that fails,
/// e.g. because the camera was unplugged, ends only itself.
/// </summary>
public sealed class MatchService(MatchSetup setup, MatchControl control, MatchBoard board, TablePlayers players, IHostApplicationLifetime lifetime,
    ILogger<MatchService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(async () =>
    {
        try
        {
            // Loaded once, before any camera: loading it and the first, slow run would only pile up frames.
            using var detector = new YoloOnnxDetector(DetectorOptions.Load(setup.Detector));
            using (var blank = new Mat(detector.InputHeight, detector.InputWidth, MatType.CV_8UC3, Scalar.Black))
                detector.Detect(blank);
            if (detector.Provider == "CPU") logger.LogWarning("The detector runs on the CPU, too slow for a live match");

            board.Waiting(Evening());
            // A recording was named to be played, so its first match needs no button.
            for (var start = setup.Video is not null; !stoppingToken.IsCancellationRequested; start = false)
            {
                if (!start) await control.WaitForStart(stoppingToken);
                board.Starting();
                try
                {
                    control.Run(stop => Play(detector, stop), stoppingToken);
                    board.Waiting(Evening());
                }
                catch (Exception e)
                {
                    logger.LogError(e, "The match failed");
                    board.Failed(e.Message, Evening());
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Ctrl+C between matches.
        }
        catch (Exception e)
        {
            logger.LogError(e, "No match can be played");
            Environment.ExitCode = 1;
            lifetime.StopApplication();
        }
    }, CancellationToken.None);

    private EveningRanking Evening() =>
        EveningRanking.Load(setup.MatchesDirectory, DateTime.Now, setup.Live.EveningStartHour, setup.Live.RankingSize, logger);

    private void Play(YoloOnnxDetector detector, CancellationToken stop)
    {
        var gapPeriods = CameraOptions.Load(setup.Camera).Stability!.GapPeriods;
        var evening = Evening(); // again: the last match may have been yesterday's
        var camera = Open();
        var started = DateTime.Now;
        var folder = Path.Combine(setup.MatchesDirectory, EveningRanking.FolderName(started));
        logger.LogInformation("Match from {Source}, {Width}x{Height} at {Fps:F0} fps, detector on {Provider}, into {Folder}",
            setup.Video ?? "the camera", camera.Width, camera.Height, camera.Fps, detector.Provider, folder);

        board.Playing(started, evening);
        var report = new LiveMatch(setup.Live, setup.Configs, logger).Play(camera, gapPeriods, detector, folder, setup.Video, stop,
            (update, score, capturedAt) => board.Add(update, score, UnixMs(capturedAt)), () => players.Current,
            setup.Live.Replay ? clip => board.Replay(GoalReplay.Of(clip, Path.GetFileName(folder), setup.Live)) : null,
            board.Saving);

        var result = report.Result;
        logger.LogInformation("Match over ({End}) after {Seconds:F1} s: {Left}:{Right}, {Shots} shots, saved in {Folder}",
            report.End, result.DurationSeconds, result.Score.Left, result.Score.Right, result.Shots.Count, folder);
        logger.LogInformation("{Processed} frames analysed, {Dropped} dropped, detection {Detect:F1} ms a frame",
            report.Summary.Processed, report.Dropped, report.Summary.Timings.Detect);
        if (report.Latency is { } latency)
            logger.LogInformation("Delay from capture: p50 {P50:F0}, p99 {P99:F0}, max {Max:F0} ms", latency.P50, latency.P99, latency.Max);
        var c = report.Camera;
        logger.LogInformation("Camera: {Frames} frames, {Dropped} lost{At}", c.Frames, c.Dropped, c.DroppedAt.Count == 0 ? ""
            : " in seconds " + string.Join(", ", c.DroppedAt.Take(20).Select(p => $"{p.Key} ({p.Value})")) + (c.DroppedAt.Count > 20 ? ", ..." : ""));
        if (c.Decode is { } decode)
            logger.LogInformation("Decoding a frame: p50 {P50:F1}, p99 {P99:F1}, max {Max:F1} ms", decode.P50, decode.P99, decode.Max);
        if (c.Arrival is { } arrival)
            logger.LogInformation("From capture to decoded in the camera thread: p50 {P50:F1}, p99 {P99:F1}, max {Max:F1} ms (one frame is {Period:F1})",
                arrival.P50, arrival.P99, arrival.Max, 1000 / camera.Fps);
        if (report.Recording is { Error: null } r)
            logger.LogInformation("Recorded {Frames} frames: {Repeated} repeated, {Skipped} skipped, {Dropped} lost by slow writing",
                r.Frames, r.Repeated, r.Skipped, r.Dropped);
        else if (report.Recording is { } failed)
            logger.LogWarning("The match has no complete recording: {Error}", failed.Error);
    }

    /// <summary>The browser has no monotonic clock in common with the camera, only the time of day.</summary>
    private static double? UnixMs(TimeSpan? capturedAt) => capturedAt is { } at
        ? (DateTimeOffset.UtcNow - (VideoFrame.MonotonicNow - at) - DateTimeOffset.UnixEpoch).TotalMilliseconds
        : null;

    private IFrameSource Open()
    {
        if (setup.Video is not null) return new ReplayCameraSource(setup.Video);
        var camera = new CameraFrameSource(CameraOptions.Load(setup.Camera));
        foreach (var mismatch in camera.Mismatches) logger.LogWarning("Camera {Device}: {Mismatch}", camera.Device, mismatch);
        return camera;
    }
}
