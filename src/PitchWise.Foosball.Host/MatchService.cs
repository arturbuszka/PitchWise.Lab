using System.Globalization;
using OpenCvSharp;
using PitchWise.Foosball.Vision.Analysis;
using PitchWise.Foosball.Vision.Detection;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Host;

/// <param name="Video">An MJPEG recording to play instead of the camera; null is the camera.</param>
public sealed record MatchSetup(LiveOptions Live, AnalysisConfigs Configs, string Detector, string Camera, string? Video);

/// <summary>Plays one match in the background, then ends the program.</summary>
public sealed class MatchService(MatchSetup setup, IHostApplicationLifetime lifetime, ILogger<MatchService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(() =>
    {
        try
        {
            Play(stoppingToken);
        }
        catch (Exception e)
        {
            logger.LogError(e, "The match failed");
            Environment.ExitCode = 1;
        }
        finally
        {
            lifetime.StopApplication();
        }
    }, CancellationToken.None);

    private void Play(CancellationToken stop)
    {
        // The detector before the camera: loading it and the first, slow run would only pile up frames.
        using var detector = new YoloOnnxDetector(DetectorOptions.Load(setup.Detector));
        using (var blank = new Mat(detector.InputHeight, detector.InputWidth, MatType.CV_8UC3, Scalar.Black))
            detector.Detect(blank);
        if (detector.Provider == "CPU") logger.LogWarning("The detector runs on the CPU, too slow for a live match");

        var camera = Open();
        var folder = Path.GetFullPath(Path.Combine(setup.Live.MatchesDirectory,
            DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture)));
        logger.LogInformation("Match from {Source}, {Width}x{Height} at {Fps:F0} fps, detector on {Provider}, into {Folder}",
            setup.Video ?? "the camera", camera.Width, camera.Height, camera.Fps, detector.Provider, folder);

        var gapPeriods = CameraOptions.Load(setup.Camera).Stability!.GapPeriods;
        var report = new LiveMatch(setup.Live, setup.Configs, logger).Play(camera, gapPeriods, detector, folder, setup.Video, stop);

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

    private IFrameSource Open()
    {
        if (setup.Video is not null) return new ReplayCameraSource(setup.Video);
        var camera = new CameraFrameSource(CameraOptions.Load(setup.Camera));
        foreach (var mismatch in camera.Mismatches) logger.LogWarning("Camera {Device}: {Mismatch}", camera.Device, mismatch);
        return camera;
    }
}
