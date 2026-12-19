using System.Collections.Concurrent;
using System.Diagnostics;
using OpenCvSharp;
using PitchWise.Engine;
using PitchWise.Foosball.Vision.Calibration;
using PitchWise.Foosball.Vision.Detection;
using PitchWise.Foosball.Vision.Frames;
using PitchWise.Foosball.Vision.Tracking;

namespace PitchWise.Foosball.Vision.Analysis;

/// <summary>Config files one analysis is made with.</summary>
public sealed record AnalysisConfigs(string Calibration, string Table, string Engine, string Tracker, string Rules)
{
    /// <summary>The table, engine, tracker and rules configs of a <c>configs/foosball</c> folder.</summary>
    public static AnalysisConfigs FromDirectory(string configDirectory, string calibration) => new(
        calibration,
        Path.Combine(configDirectory, "table.json"),
        Path.Combine(configDirectory, "engine.json"),
        Path.Combine(configDirectory, "tracker.json"),
        Path.Combine(configDirectory, "rules.json"));
}

/// <param name="Processed">Frames analysed so far.</param>
/// <param name="Planned">Frames the run will analyse in total; 0 when unknown, e.g. from a live camera.</param>
/// <param name="FramesPerSecond">Analysis speed so far, in processed frames per wall-clock second.</param>
public sealed record AnalysisProgress(int Processed, int Planned, double FramesPerSecond)
{
    public double Fraction => Planned > 0 ? Math.Min(1, (double)Processed / Planned) : 0;
}

/// <summary>What a finished run counted, for the CLI's report and tuning.</summary>
public sealed record AnalysisSummary(
    int Processed, int BallMeasured, int BallPredicted, int BallLost, IReadOnlyList<int> RodMeasured,
    FrameTimings Timings);

/// <summary>Milliseconds per analysed frame, by stage, to find what limits the speed.</summary>
/// <remarks>
/// <paramref name="Decode"/> and the detector's letterbox run on a reading thread, alongside the rest, so
/// they overlap the other stages. <paramref name="WaitForFrame"/> is how long the main loop stood idle
/// because that thread had no frame ready: near zero means the network, not the reading, sets the pace.
/// </remarks>
/// <param name="Decode">Reading frames from the video, including those skipped by the stride.</param>
/// <param name="WaitForFrame">Main loop waiting for the reading thread.</param>
/// <param name="Detect">The whole detector call; <paramref name="Detector"/> splits it when the detector measures itself.</param>
/// <param name="Tracking">Ball and rod tracking, the <c>world_state.jsonl</c> line and the caller's <c>onObservation</c>.</param>
/// <param name="Overlay">Drawing the overlay, only on frames that are shown or rendered.</param>
/// <param name="Render">Encoding <c>render.mp4</c>.</param>
/// <param name="LiveView">The caller's <c>onFrame</c>, e.g. the App copying the frame for display.</param>
/// <param name="Total">Wall clock; the main loop's stages leave out only its own bookkeeping.</param>
public sealed record FrameTimings(
    double Decode, double WaitForFrame, double Detect, DetectorFrameTimings? Detector, double Tracking, double Overlay, double Render,
    double LiveView, double Total);

/// <summary>The detector's own phases, in milliseconds per analysed frame.</summary>
public sealed record DetectorFrameTimings(double Letterbox, double Inference, double Decode);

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
    /// <param name="writeRender">Also write <c>render.mp4</c>; encoding it costs about a third of the run.</param>
    public static AnalysisSummary RunToFolder(string video, string folder, AnalysisConfigs configs, IFoosballDetector detector,
        int stride = 1, int maxFrames = 0, Action<Mat, AnalysisProgress>? onFrame = null, CancellationToken cancellation = default,
        bool writeRender = true, TimeSpan frameInterval = default)
    {
        Directory.CreateDirectory(folder);
        File.Delete(Path.Combine(folder, AnalysisFolder.SessionFile));
        File.Delete(Path.Combine(folder, AnalysisFolder.ResultFile));
        File.Delete(Path.Combine(folder, AnalysisFolder.HeatmapFile));
        var render = Path.Combine(folder, AnalysisFolder.RenderFile);
        File.Delete(render); // one from an earlier run would no longer match world_state.jsonl

        var worldState = Path.Combine(folder, AnalysisFolder.WorldStateFile);
        var summary = Run(video, writeRender ? render : null, worldState,
            configs, detector, stride, maxFrames, onFrame, cancellation, frameInterval);

        var table = TableModel.Load(configs.Table);
        var result = FoosballResult.FromWorldState(worldState, FoosballEngineConfig.Load(configs.Engine, table), table,
            ShotOptions.Load(configs.Rules), GoalOptions.Load(configs.Rules), HeatmapOptions.Load(configs.Rules),
            TrackerOptions.Load(configs.Tracker).Speed);
        SaveFolder(folder, configs, result, video);
        return summary;
    }

    /// <summary>
    /// Completes a folder that already has its <c>world_state.jsonl</c>: the result, the heatmap, copies of the
    /// configs and, last, <c>session.json</c>. Shared by a recording's analysis and a live match.
    /// </summary>
    /// <param name="video">The recording the folder belongs to; null leaves out <c>session.json</c>, as there is nothing to open.</param>
    public static void SaveFolder(string folder, AnalysisConfigs configs, FoosballResult result, string? video)
    {
        result.Save(Path.Combine(folder, AnalysisFolder.ResultFile));
        HeatmapImage.Save(result, TableModel.Load(configs.Table), HeatmapOptions.Load(configs.Rules), Path.Combine(folder, AnalysisFolder.HeatmapFile));

        // Snapshots, so the folder still describes this run after the configs in the repo change.
        File.Copy(configs.Calibration, Path.Combine(folder, AnalysisFolder.CalibrationFile), overwrite: true);
        File.Copy(configs.Table, Path.Combine(folder, AnalysisFolder.TableFile), overwrite: true);
        File.Copy(configs.Engine, Path.Combine(folder, AnalysisFolder.EngineFile), overwrite: true);
        File.Copy(configs.Tracker, Path.Combine(folder, AnalysisFolder.TrackerFile), overwrite: true);
        File.Copy(configs.Rules, Path.Combine(folder, AnalysisFolder.RulesFile), overwrite: true);
        if (video is not null) new AnalysisFolder(Path.GetFullPath(video)).Save(folder);
    }

    /// <summary>Tracks the recording and writes the review video when <paramref name="renderPath"/> is set, the engine's input when <paramref name="worldStatePath"/> is.</summary>
    /// <param name="stride">Analyse every Nth frame; the review video plays at fps / N so its speed stays real.</param>
    /// <param name="maxFrames">Stop after this many analysed frames; 0 means the whole recording.</param>
    /// <param name="onFrame">Gets finished frames with their overlay, for a live view. The image is only valid during the call.</param>
    /// <param name="frameInterval">
    /// Least time between two <paramref name="onFrame"/> calls; zero gets every frame. Frames neither shown
    /// nor written skip the overlay, which is most of its cost when there is no review video.
    /// </param>
    public static AnalysisSummary Run(string video, string? renderPath, string? worldStatePath, AnalysisConfigs configs,
        IFoosballDetector detector, int stride = 1, int maxFrames = 0, Action<Mat, AnalysisProgress>? onFrame = null,
        CancellationToken cancellation = default, TimeSpan frameInterval = default)
    {
        using var source = new VideoFileFrameSource(video);
        return Run(source, renderPath, worldStatePath, configs, detector, stride, maxFrames, onFrame, cancellation, frameInterval);
    }

    /// <summary>
    /// The same pass over any <see cref="IFrameSource"/>, a recording or a live camera, so both go through
    /// one pipeline. The caller keeps ownership of <paramref name="source"/>. A source without an end runs
    /// until <paramref name="maxFrames"/> or <paramref name="cancellation"/> stops it.
    /// </summary>
    /// <param name="readAhead">
    /// Frames decoded and prepared ahead of the network. Two keep the GPU busy on a recording; live, each one
    /// waiting when the analysis is behind only adds a frame's delay (<c>docs/foosball/live.md</c>), so 1.
    /// </param>
    /// <param name="onObservation">
    /// Gets every analysed frame as the engine's input, to count a match while it runs (<see cref="FoosballMatch"/>),
    /// with the frame's <see cref="VideoFrame.CapturedAt"/>, to measure the delay. Called on the analysis thread.
    /// </param>
    public static AnalysisSummary Run(IFrameSource source, string? renderPath, string? worldStatePath, AnalysisConfigs configs,
        IFoosballDetector detector, int stride = 1, int maxFrames = 0, Action<Mat, AnalysisProgress>? onFrame = null,
        CancellationToken cancellation = default, TimeSpan frameInterval = default, int readAhead = 2,
        Action<FrameObservation, TimeSpan?>? onObservation = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(readAhead, 1);
        var table = TableModel.Load(configs.Table);
        var options = TrackerOptions.Load(configs.Tracker);
        var calibration = TableCalibration.Load(configs.Calibration, new Size(source.Width, source.Height), table);
        var ballTracker = new BallTracker(calibration, FoosballEngineConfig.Load(configs.Engine, table), options);
        var ballOverlay = new TrackOverlay(ballTracker, options.TrailSeconds, new BallSpeedMeter(options.Speed));
        var rodTracker = new RodTracker(calibration, options);
        var rodOverlay = new RodOverlay(new HeightProjection(calibration, options), options.RodHeight);

        using var writer = renderPath is null ? null : OpenWriter(renderPath, source.Fps / stride, new Size(source.Width, source.Height));
        using var dump = worldStatePath is null ? null : new WorldStateJsonl(new StreamWriter(worldStatePath),
            new WorldStateJsonl.Header(source.Fps, stride, table.Length, table.Width, NormalizedCoords: false), ownsWriter: true);

        // 0 when neither the source nor maxFrames bounds the run.
        var fromSource = source.FrameCount is { } total ? (int)((total + stride - 1) / stride) : 0;
        var planned = maxFrames > 0 && fromSource > 0 ? Math.Min(maxFrames, fromSource) : Math.Max(maxFrames, fromSource);

        int processed = 0, measured = 0, predicted = 0, lost = 0;
        var rodMeasured = new int[table.Rods.Count];
        Stopwatch decodeTime = new(), waitTime = new(), detectTime = new(), trackTime = new(), overlayTime = new(),
            renderTime = new(), liveTime = new();
        // The detector may have run before (a reused instance), so only this run's share counts.
        var detectorStart = Snapshot(detector.Timings);
        var clock = Stopwatch.StartNew();
        TimeSpan? lastShown = null;

        // Decoding and letterboxing on their own thread, readAhead frames ahead, so the GPU is not left
        // waiting for the CPU. The small bound keeps memory flat; the reader also stops on its own after
        // maxFrames, since nothing would take more.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        using var queue = new BlockingCollection<(VideoFrame Frame, DetectorInput? Input)>(boundedCapacity: readAhead);
        var reader = Task.Factory.StartNew(
            () => ReadAhead(source, detector, stride, maxFrames, queue, decodeTime, stop.Token),
            stop.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            while (true)
            {
                waitTime.Start();
                // False once the reader has called CompleteAdding and the queue is empty.
                var more = queue.TryTake(out var item, Timeout.Infinite, stop.Token);
                waitTime.Stop();
                if (!more) break;
                var (frame, input) = item;

                using (frame)
                using (input)
                {
                    cancellation.ThrowIfCancellationRequested();

                    detectTime.Start();
                    var detections = detector.Detect(frame.Image, input);
                    detectTime.Stop();

                    trackTime.Start();
                    var ball = ballTracker.Step(detections, frame.Timestamp);
                    if (ball.State.Confidence <= 0) lost++;
                    else if (ball.State.Interpolated) predicted++;
                    else measured++;
                    var rods = rodTracker.Step(detections, frame.Timestamp);
                    for (var i = 0; i < rods.Count; i++)
                        if (rods[i].Measured) rodMeasured[i]++;
                    if (dump is not null || onObservation is not null)
                    {
                        var observation = ObservationBuilder.Build(frame.Index, frame.Timestamp, ball, rods);
                        dump?.Append(observation);
                        onObservation?.Invoke(observation, frame.CapturedAt);
                    }
                    ballOverlay.Record(ball, frame.Timestamp);
                    trackTime.Stop();

                    processed++;
                    var show = onFrame is not null && (lastShown is null || clock.Elapsed - lastShown >= frameInterval);
                    if (show || writer is not null)
                    {
                        overlayTime.Start();
                        rodOverlay.Draw(frame.Image, rods);
                        ballOverlay.DrawRecorded(frame.Image, ball);
                        overlayTime.Stop();
                        renderTime.Start();
                        writer?.Write(frame.Image);
                        renderTime.Stop();
                    }
                    if (show)
                    {
                        lastShown = clock.Elapsed;
                        liveTime.Start();
                        onFrame!(frame.Image, new AnalysisProgress(processed, planned > 0 ? Math.Max(planned, processed) : 0,
                            processed / Math.Max(clock.Elapsed.TotalSeconds, 1e-6)));
                        liveTime.Stop();
                    }
                }
            }
            // The queue ends both when the recording does and when reading failed: tell them apart.
            reader.GetAwaiter().GetResult();
        }
        finally
        {
            // On a stop or an error here, end the reader before the source it reads is disposed, and give
            // back the frames and buffers it had queued.
            stop.Cancel();
            try { reader.Wait(); }
            catch (AggregateException) { } // already surfaced above, or a consequence of this stop
            while (queue.TryTake(out var left))
            {
                left.Input?.Dispose();
                left.Frame.Dispose();
            }
        }

        var per = (double)Math.Max(1, processed);
        double Ms(TimeSpan time) => time.TotalMilliseconds / per;
        var detectorEnd = Snapshot(detector.Timings);
        var detectorTimings = detectorStart is { } a && detectorEnd is { } b
            ? new DetectorFrameTimings(Ms(b.Letterbox - a.Letterbox), Ms(b.Inference - a.Inference), Ms(b.Decode - a.Decode))
            : null;
        var timings = new FrameTimings(Ms(decodeTime.Elapsed), Ms(waitTime.Elapsed), Ms(detectTime.Elapsed), detectorTimings, Ms(trackTime.Elapsed),
            Ms(overlayTime.Elapsed), Ms(renderTime.Elapsed), Ms(liveTime.Elapsed), Ms(clock.Elapsed));
        return new AnalysisSummary(processed, measured, predicted, lost, rodMeasured, timings);
    }

    /// <summary>The reading thread: decodes, skips by stride, prepares the detector's input and queues both.</summary>
    private static void ReadAhead(IFrameSource source, IFoosballDetector detector, int stride, int maxFrames,
        BlockingCollection<(VideoFrame, DetectorInput?)> queue, Stopwatch decodeTime, CancellationToken stop)
    {
        try
        {
            var queued = 0;
            using var frames = source.ReadFrames().GetEnumerator();
            while (maxFrames <= 0 || queued < maxFrames)
            {
                decodeTime.Start();
                var more = frames.MoveNext();
                decodeTime.Stop();
                if (!more) break;

                var frame = frames.Current;
                if (frame.Index % stride != 0)
                {
                    frame.Dispose();
                    continue;
                }
                DetectorInput? input = null;
                try
                {
                    input = detector.Prepare(frame.Image);
                    queue.Add((frame, input), stop); // waits while the queue is full
                }
                catch
                {
                    input?.Dispose();
                    frame.Dispose();
                    throw;
                }
                queued++;
            }
        }
        finally
        {
            queue.CompleteAdding();
        }
    }

    private static (TimeSpan Letterbox, TimeSpan Inference, TimeSpan Decode)? Snapshot(DetectorTimings? timings) =>
        timings is null ? null : (timings.Letterbox, timings.Inference, timings.Decode);

    private static VideoWriter OpenWriter(string path, double fps, Size size)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        // MPEG-4 caps the timebase denominator at 65535, so 239.493 fps cannot be stored exactly.
        var writer = new VideoWriter(path, FourCC.FromString("mp4v"), Math.Round(fps, 2), size);
        if (writer.IsOpened()) return writer;
        writer.Dispose();
        throw new IOException($"Cannot write {path}");
    }
}
