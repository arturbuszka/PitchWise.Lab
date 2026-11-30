using System.Diagnostics;
using OpenCvSharp;
using PitchWise.Engine;
using PitchWise.Foosball.Vision.Calibration;
using PitchWise.Foosball.Vision.Detection;
using PitchWise.Foosball.Vision.Frames;
using PitchWise.Foosball.Vision.Tracking;

namespace PitchWise.Foosball.Vision.Analysis;

/// <summary>Config files one analysis is made with.</summary>
public sealed record AnalysisConfigs(string Calibration, string Table, string Engine, string Tracker)
{
    /// <summary>The table, engine and tracker configs of a <c>configs/foosball</c> folder.</summary>
    public static AnalysisConfigs FromDirectory(string configDirectory, string calibration) => new(
        calibration,
        Path.Combine(configDirectory, "table.json"),
        Path.Combine(configDirectory, "engine.json"),
        Path.Combine(configDirectory, "tracker.json"));
}

/// <param name="Processed">Frames analysed so far.</param>
/// <param name="Planned">Frames the run will analyse in total.</param>
/// <param name="FramesPerSecond">Analysis speed so far, in processed frames per wall-clock second.</param>
public sealed record AnalysisProgress(int Processed, int Planned, double FramesPerSecond)
{
    public double Fraction => Planned > 0 ? Math.Min(1, (double)Processed / Planned) : 0;
}

/// <summary>What a finished run counted, for the CLI's report and tuning.</summary>
public sealed record AnalysisSummary(
    int Processed, int BallMeasured, int BallPredicted, int BallLost, IReadOnlyList<int> RodMeasured,
    double DetectorMsPerFrame, double TotalMsPerFrame);

/// <summary>
/// The whole offline pass over one recording: detection, ball and rod tracking, the engine's input
/// (<c>world_state.jsonl</c>) and a review video with the overlay. Shared by the CLI and PitchWise.App, so
/// both produce the same folder.
/// </summary>
public static class FoosballAnalysis
{
    /// <summary>
    /// Analyses <paramref name="video"/> into <paramref name="folder"/> as <see cref="AnalysisFolder"/>
    /// describes it. The folder counts as complete only once <c>session.json</c> is written, which happens
    /// last: a stopped or failed run leaves no session, so it is never opened as a finished analysis.
    /// </summary>
    /// <exception cref="OperationCanceledException">The run was stopped through <paramref name="cancellation"/>.</exception>
    public static AnalysisSummary RunToFolder(string video, string folder, AnalysisConfigs configs, IFoosballDetector detector,
        int stride = 1, int maxFrames = 0, Action<Mat, AnalysisProgress>? onFrame = null, CancellationToken cancellation = default)
    {
        Directory.CreateDirectory(folder);
        File.Delete(Path.Combine(folder, AnalysisFolder.SessionFile));

        var summary = Run(video, Path.Combine(folder, AnalysisFolder.RenderFile), Path.Combine(folder, AnalysisFolder.WorldStateFile),
            configs, detector, stride, maxFrames, onFrame, cancellation);

        // Snapshots, so the folder still describes this run after the configs in the repo change.
        File.Copy(configs.Calibration, Path.Combine(folder, AnalysisFolder.CalibrationFile), overwrite: true);
        File.Copy(configs.Table, Path.Combine(folder, AnalysisFolder.TableFile), overwrite: true);
        File.Copy(configs.Engine, Path.Combine(folder, AnalysisFolder.EngineFile), overwrite: true);
        File.Copy(configs.Tracker, Path.Combine(folder, AnalysisFolder.TrackerFile), overwrite: true);
        new AnalysisFolder(Path.GetFullPath(video)).Save(folder);
        return summary;
    }

    /// <summary>Tracks the recording and writes the review video, plus the engine's input when <paramref name="worldStatePath"/> is set.</summary>
    /// <param name="stride">Analyse every Nth frame; the review video plays at fps / N so its speed stays real.</param>
    /// <param name="maxFrames">Stop after this many analysed frames; 0 means the whole recording.</param>
    /// <param name="onFrame">Gets every finished frame with its overlay, for a live view. The image is only valid during the call.</param>
    public static AnalysisSummary Run(string video, string renderPath, string? worldStatePath, AnalysisConfigs configs,
        IFoosballDetector detector, int stride = 1, int maxFrames = 0, Action<Mat, AnalysisProgress>? onFrame = null,
        CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, 1);
        var table = TableModel.Load(configs.Table);
        var options = TrackerOptions.Load(configs.Tracker);
        using var source = new VideoFileFrameSource(video);
        var calibration = TableCalibration.Load(configs.Calibration, new Size(source.Width, source.Height), table);
        var ballTracker = new BallTracker(calibration, FoosballEngineConfig.Load(configs.Engine, table), options);
        var ballOverlay = new TrackOverlay(ballTracker, options.TrailSeconds);
        var rodTracker = new RodTracker(calibration, options);
        var rodOverlay = new RodOverlay(new HeightProjection(calibration, options), options.RodHeight);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(renderPath))!);
        // MPEG-4 caps the timebase denominator at 65535, so 239.493 fps cannot be stored exactly.
        using var writer = new VideoWriter(renderPath, FourCC.FromString("mp4v"), Math.Round(source.Fps / stride, 2),
            new Size(source.Width, source.Height));
        if (!writer.IsOpened()) throw new IOException($"Cannot write {renderPath}");
        using var dump = worldStatePath is null ? null : new WorldStateJsonl(new StreamWriter(worldStatePath),
            new WorldStateJsonl.Header(source.Fps, stride, table.Length, table.Width, NormalizedCoords: false), ownsWriter: true);

        int total;
        using (var probe = new VideoCapture(video))
            total = (int)probe.Get(VideoCaptureProperties.FrameCount);
        var planned = maxFrames > 0 ? Math.Min(maxFrames, (total + stride - 1) / stride) : (total + stride - 1) / stride;

        int processed = 0, measured = 0, predicted = 0, lost = 0;
        var rodMeasured = new int[table.Rods.Count];
        var detectTime = new Stopwatch();
        var clock = Stopwatch.StartNew();
        foreach (var frame in source.ReadFrames())
        {
            using (frame)
            {
                cancellation.ThrowIfCancellationRequested();
                if (frame.Index % stride != 0) continue;

                detectTime.Start();
                var detections = detector.Detect(frame.Image);
                detectTime.Stop();

                var ball = ballTracker.Step(detections, frame.Timestamp);
                if (ball.State.Confidence <= 0) lost++;
                else if (ball.State.Interpolated) predicted++;
                else measured++;
                var rods = rodTracker.Step(detections, frame.Timestamp);
                for (var i = 0; i < rods.Count; i++)
                    if (rods[i].Measured) rodMeasured[i]++;
                dump?.Append(ObservationBuilder.Build(frame.Index, frame.Timestamp, ball, rods));

                rodOverlay.Draw(frame.Image, rods);
                ballOverlay.Draw(frame.Image, ball, frame.Timestamp);
                writer.Write(frame.Image);
                processed++;
                onFrame?.Invoke(frame.Image, new AnalysisProgress(processed, Math.Max(planned, processed),
                    processed / Math.Max(clock.Elapsed.TotalSeconds, 1e-6)));
                if (maxFrames > 0 && processed >= maxFrames) break;
            }
        }

        var per = (double)Math.Max(1, processed);
        return new AnalysisSummary(processed, measured, predicted, lost, rodMeasured,
            detectTime.Elapsed.TotalMilliseconds / per, clock.Elapsed.TotalMilliseconds / per);
    }
}
