using System.Diagnostics;
using System.Globalization;
using OpenCvSharp;
using PitchWise.Foosball;
using PitchWise.Foosball.Vision.Analysis;
using PitchWise.Foosball.Vision.Calibration;
using PitchWise.Foosball.Vision.Detection;
using PitchWise.Foosball.Vision.Frames;
using PitchWise.Foosball.Vision.Tracking;

/// <summary>The <c>foosball</c> commands: offline analysis of table recordings.</summary>
static class FoosballCommands
{
    public const string DefaultDetectorConfig = "configs/foosball/detector.json";
    public const string DefaultTableConfig = "configs/foosball/table.json";
    public const string DefaultEngineConfig = "configs/foosball/engine.json";
    public const string DefaultTrackerConfig = "configs/foosball/tracker.json";
    public const string DefaultRulesConfig = "configs/foosball/rules.json";
    public const string DefaultCameraConfig = "configs/foosball/camera.json";

    /// <summary>
    /// Reads the camera for <paramref name="seconds"/> after its warm-up and checks the frame rate against the
    /// stability section of the config (step 6.1). Only reads and drops frames, so it measures the source alone.
    /// Ctrl+C ends early with the report so far. Returns 0 when stable.
    /// </summary>
    /// <param name="snapshot">Saves the first frame after the warm-up, e.g. for calibrating the table.</param>
    public static int Camera(string cameraConfig, double seconds, string? snapshot)
    {
        var options = CameraOptions.Load(cameraConfig);
        var stability = options.Stability!;
        using var source = new CameraFrameSource(options);
        Console.WriteLine($"{source.Device}: {source.Width}x{source.Height} at {source.Fps:F0} fps, " +
            $"measuring {seconds:F0} s after {stability.WarmupSeconds:F0} s warm-up");
        foreach (var mismatch in source.Mismatches) Console.WriteLine($"  warning: {mismatch}");

        var stop = false;
        ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; stop = true; };
        Console.CancelKeyPress += onCancel;
        try
        {
            var meter = new FrameRateMeter(source.Fps, stability);
            var end = stability.WarmupSeconds + seconds;
            var nextLine = stability.WarmupSeconds + 10;
            long framesAtLine = 0;
            foreach (var frame in source.ReadFrames())
                using (frame)
                {
                    var t = frame.Timestamp.TotalSeconds;
                    if (t >= end || stop) break;
                    meter.Add(frame.Timestamp);
                    if (snapshot is not null && t >= stability.WarmupSeconds)
                    {
                        Cv2.ImWrite(snapshot, frame.Image);
                        Console.WriteLine($"  snapshot: {snapshot}");
                        snapshot = null;
                    }
                    if (t >= nextLine)
                    {
                        var r = meter.Report();
                        Console.WriteLine($"  {r.Seconds,5:F0} s: last 10 s {(r.Frames - framesAtLine) / 10.0:F1} fps, " +
                            $"min/s {r.MinSecondFps}, dropped {r.Dropped}, max gap {r.MaxGapMs:F1} ms");
                        framesAtLine = r.Frames;
                        nextLine += 10;
                    }
                }

            var report = meter.Report();
            Console.WriteLine($"frames: {report.Frames} in {report.Seconds:F1} s, mean {report.MeanFps:F2} fps, " +
                $"fewest in a second {report.MinSecondFps?.ToString() ?? "-"} (need {stability.MinSecondFps})");
            Console.WriteLine($"dropped: {report.Dropped} ({100 * report.DroppedShare:F3}%, allowed {100 * stability.MaxDroppedShare:F3}%), " +
                $"longest gap {report.MaxGapMs:F1} ms");
            Console.WriteLine(report.Stable ? "STABLE" : "NOT STABLE");
            return report.Stable ? 0 : 1;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    /// <summary>
    /// Runs the detector over a recording and writes it back with boxes drawn. Prints the share of
    /// processed frames with a ball, the quick health check of the model on new footage.
    /// </summary>
    /// <param name="stride">Process every Nth frame; the output plays at fps / N so its speed stays real.</param>
    /// <param name="maxFrames">Stop after this many processed frames; 0 means the whole file.</param>
    public static int Detect(string input, string output, string detectorConfig, int stride, int maxFrames)
    {
        if (stride < 1)
        {
            Console.Error.WriteLine("--stride must be at least 1");
            return 1;
        }
        using var source = new VideoFileFrameSource(input);
        using var detector = new YoloOnnxDetector(DetectorOptions.Load(detectorConfig));
        int withBall = 0;
        var processed = ProcessVideo(source, detector, input, output, stride, maxFrames, (frame, detections) =>
        {
            if (detections.Ball is not null) withBall++;
            DetectionOverlay.Draw(frame.Image, detections);
        });
        if (processed < 0) return 1;
        Console.WriteLine($"with ball: {Percent(withBall, processed)}");
        return 0;
    }

    /// <summary>
    /// Tracks the ball and the rods through a recording and writes it back with both drawn. Prints how many
    /// frames were measured, predicted and lost, which is what tracker tuning is judged by.
    /// </summary>
    public static int Track(string input, string output, string? calibration, string tableConfig, string engineConfig,
        string trackerConfig, string detectorConfig, int stride, int maxFrames) =>
        // Track writes no result, so the rules are not read.
        RunAnalysis(input, calibration, tableConfig, engineConfig, trackerConfig, DefaultRulesConfig, detectorConfig, (configs, detector, progress) =>
        {
            var summary = FoosballAnalysis.Run(input, output, null, configs, detector, stride, maxFrames, progress);
            Console.WriteLine($"written: {output}");
            return summary;
        });

    /// <summary>
    /// Like <c>analyze</c> for football: one folder with <c>world_state.jsonl</c>, the observations the
    /// engine replays, <c>render.mp4</c>, and what PitchWise.App needs to open it (see <see cref="AnalysisFolder"/>).
    /// <c>result.json</c> holds the statistics, see <see cref="FoosballResult"/>.
    /// </summary>
    /// <param name="outDir">Null puts it beside the recording, where PitchWise.App looks for it.</param>
    /// <param name="calibration">Null takes the recording's <c>film.calib.json</c>.</param>
    /// <param name="writeRender">False skips <c>render.mp4</c>, which PitchWise.App does not need.</param>
    public static int Analyze(string input, string? outDir, string? calibration, string tableConfig, string engineConfig,
        string trackerConfig, string rulesConfig, string detectorConfig, int stride, int maxFrames, bool writeRender = true)
    {
        var folder = outDir ?? AnalysisFolder.ForVideo(input);
        return RunAnalysis(input, calibration ?? AnalysisFolder.CalibrationForVideo(input), tableConfig, engineConfig,
            trackerConfig, rulesConfig, detectorConfig, (configs, detector, progress) =>
            {
                var summary = FoosballAnalysis.RunToFolder(input, folder, configs, detector, stride, maxFrames, progress,
                    writeRender: writeRender);
                Console.WriteLine($"written: {folder}");
                var result = FoosballResult.Load(Path.Combine(folder, AnalysisFolder.ResultFile));
                PrintPossession(result);
                PrintSummary(result);
                return summary;
            });
    }

    private static int RunAnalysis(string input, string? calibration, string tableConfig, string engineConfig,
        string trackerConfig, string rulesConfig, string detectorConfig,
        Func<AnalysisConfigs, IFoosballDetector, Action<Mat, AnalysisProgress>, AnalysisSummary> run)
    {
        if (calibration is null || !File.Exists(calibration))
        {
            Console.Error.WriteLine($"no calibration {calibration}: pass --calib <calib.json>, see foosball calibrate");
            return 1;
        }
        var table = TableModel.Load(tableConfig);
        using var detector = new YoloOnnxDetector(DetectorOptions.Load(detectorConfig));
        Console.WriteLine($"{input}: detector on {detector.Provider}");

        var lastStep = -1;
        var summary = run(new AnalysisConfigs(calibration, tableConfig, engineConfig, trackerConfig, rulesConfig), detector, (_, p) =>
        {
            var step = (int)(p.Fraction * 20);
            if (step == lastStep) return;
            lastStep = step;
            Console.WriteLine($"  {step * 5}% ({p.Processed}/{p.Planned}, {p.FramesPerSecond:F1} fps)");
        });

        var n = summary.Processed;
        var t = summary.Timings;
        Console.WriteLine($"frames: {n}, all {t.Total:F1} ms/frame ({1000 / Math.Max(t.Total, 1e-6):F1} fps)");
        Console.WriteLine($"  reading thread: decode {t.Decode:F1} ms/frame; main loop: waiting for a frame {t.WaitForFrame:F1}, detect {t.Detect:F1}, tracking {t.Tracking:F1}, overlay {t.Overlay:F1}, " +
                          $"render {t.Render:F1}, live view {t.LiveView:F1} ms/frame");
        if (t.Detector is { } d)
            Console.WriteLine($"  detect = letterbox {d.Letterbox:F1} + network {d.Inference:F1} + output {d.Decode:F1} ms/frame");
        for (var i = 0; i < table.Rods.Count; i++)
            Console.WriteLine($"rod {table.Rods[i].Owner} {table.Rods[i].Role}: measured {Percent(summary.RodMeasured[i], n)}");
        Console.WriteLine($"ball measured: {Percent(summary.BallMeasured, n)}, predicted: {Percent(summary.BallPredicted, n)}, " +
                          $"lost: {Percent(summary.BallLost, n)}");
        return 0;
    }

    /// <summary>
    /// Recomputes <c>result.json</c> of an analysis folder from its <c>world_state.jsonl</c> with
    /// <paramref name="engineConfig"/> and <paramref name="rulesConfig"/>, without the video: the loop for tuning
    /// thresholds. Both configs are copied into the folder, so its snapshots keep matching the result. Ball speed
    /// settings come from the folder's own <c>tracker.json</c>, the ones its overlay was drawn with.
    /// </summary>
    public static int Stats(string folder, string engineConfig, string rulesConfig)
    {
        var worldState = Path.Combine(folder, AnalysisFolder.WorldStateFile);
        if (!File.Exists(worldState))
        {
            Console.Error.WriteLine($"{folder} has no {AnalysisFolder.WorldStateFile}: run foosball analyze first");
            return 1;
        }
        var table = TableModel.Load(Path.Combine(folder, AnalysisFolder.TableFile));
        var speed = TrackerOptions.Load(Path.Combine(folder, AnalysisFolder.TrackerFile)).Speed;
        var players = MatchPlayers.Load(folder); // world_state.jsonl knows only the sides
        var heatmap = HeatmapOptions.Load(rulesConfig);
        var result = FoosballResult.FromWorldState(worldState, FoosballEngineConfig.Load(engineConfig, table), table,
            ShotOptions.Load(rulesConfig), GoalOptions.Load(rulesConfig), heatmap, speed)
            .WithPlayers(players);
        Snapshot(engineConfig, Path.Combine(folder, AnalysisFolder.EngineFile));
        Snapshot(rulesConfig, Path.Combine(folder, AnalysisFolder.RulesFile));
        result.Save(Path.Combine(folder, AnalysisFolder.ResultFile));
        HeatmapImage.Save(result, table, heatmap, Path.Combine(folder, AnalysisFolder.HeatmapFile));
        PrintPossession(result);
        PrintSummary(result);
        Console.WriteLine($"written: {Path.Combine(folder, AnalysisFolder.ResultFile)}, {AnalysisFolder.HeatmapFile}");
        return 0;
    }

    private static void Snapshot(string config, string snapshot)
    {
        if (Path.GetFullPath(config) != Path.GetFullPath(snapshot))
            File.Copy(config, snapshot, overwrite: true);
    }

    /// <summary>The <c>players</c> block as a table, then the goals one by one.</summary>
    private static void PrintSummary(FoosballResult result)
    {
        string Name(string side, PlayerSummary p) => p.Nick is null ? side : $"{side} ({p.Nick})";
        (string Name, PlayerSummary Summary)[] rows =
            [(Name("Left", result.Players.Left), result.Players.Left), (Name("Right", result.Players.Right), result.Players.Right)];
        var width = Math.Max(6, rows.Max(r => r.Name.Length));
        Console.WriteLine($"{"player".PadRight(width)}  goals  shots (on target)  fastest     possession      own half");
        foreach (var (name, p) in rows)
            Console.WriteLine($"{name.PadRight(width)}  {p.Goals,5}  {p.Shots,5} ({p.OnTarget,2})        " +
                              $"{(p.FastestKmh is double kmh ? $"{kmh,4:F1} km/h" : "   --    "),-10}  " +
                              $"{p.PossessionSeconds,5:F1} s ({100 * p.PossessionShare,4:F1}%)  {100 * p.HalfShare,5:F1}%");
        Console.WriteLine($"goals: Left {result.Score.Left} - {result.Score.Right} Right");
        foreach (var g in result.Goals)
            Console.WriteLine(g.Rod is RodRole rod
                ? $"  {g.Seconds,7:F2} s {g.Side} {rod} {g.ShotKmh:F1} km/h"
                : $"  {g.Seconds,7:F2} s {g.Side}, author unknown");
    }

    private static void PrintPossession(FoosballResult result)
    {
        var p = result.Possession;
        string Share(PossessionShare s) => $"{s.Seconds:F1} s ({100 * s.Share:F1}%)";
        Console.WriteLine($"ball visible {p.BallVisibleSeconds:F1} of {result.DurationSeconds:F1} s; possession: " +
                          $"Left {Share(p.Left)}, Right {Share(p.Right)}, loose {Share(p.Loose)}, contested {Share(p.Contested)}");
        var minutes = result.DurationSeconds / 60;
        Console.WriteLine($"possession changes: {p.RodChanges} between rods ({p.RodChanges / minutes:F0}/min), " +
                          $"{p.SideChanges} between players ({p.SideChanges / minutes:F0}/min)");
        foreach (var rod in p.Rods)
            Console.WriteLine($"  {rod.Owner} {rod.Role}: {rod.Seconds:F1} s ({100 * rod.Share:F1}%)");
    }

    private static string Percent(int count, int total) =>
        $"{count} ({(total > 0 ? 100.0 * count / total : 0):F1}%)";

    /// <summary>Detects on every Nth frame, lets <paramref name="draw"/> mark it, and writes the result.</summary>
    /// <returns>Number of processed frames, or -1 when the output cannot be written.</returns>
    private static int ProcessVideo(VideoFileFrameSource source, YoloOnnxDetector detector, string input, string output,
        int stride, int maxFrames, Action<VideoFrame, FrameDetections> draw)
    {
        Console.WriteLine($"{input}: {source.Width}x{source.Height} @ {source.Fps:F2} fps, " +
                          $"detector on {detector.Provider}, every {stride}. frame");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        // MPEG-4 caps the timebase denominator at 65535, so 239.493 fps cannot be stored exactly.
        var outputFps = Math.Round(source.Fps / stride, 2);
        using var writer = new VideoWriter(output, FourCC.FromString("mp4v"), outputFps, new Size(source.Width, source.Height));
        if (!writer.IsOpened())
        {
            Console.Error.WriteLine($"cannot write {output}");
            return -1;
        }

        int totalFrames;
        using (var probe = new VideoCapture(input))
            totalFrames = (int)probe.Get(VideoCaptureProperties.FrameCount);
        var planned = maxFrames > 0 ? Math.Min(maxFrames, totalFrames / stride) : totalFrames / stride;
        int processed = 0, lastPercent = -1;
        var detectTime = new Stopwatch();
        var total = Stopwatch.StartNew();
        foreach (var frame in source.ReadFrames())
        {
            using (frame)
            {
                if (frame.Index % stride != 0) continue;

                detectTime.Start();
                var detections = detector.Detect(frame.Image);
                detectTime.Stop();

                draw(frame, detections);
                writer.Write(frame.Image);
                processed++;

                var percent = planned > 0 ? processed * 100 / planned : 0;
                if (percent / 5 != lastPercent / 5)
                {
                    lastPercent = percent;
                    Console.WriteLine($"  {percent}% ({processed}/{planned})");
                }
                if (maxFrames > 0 && processed >= maxFrames) break;
            }
        }

        var msPerFrame = processed > 0 ? detectTime.Elapsed.TotalMilliseconds / processed : 0;
        Console.WriteLine($"frames: {processed}, detector {msPerFrame:F1} ms/frame, " +
                          $"all {total.Elapsed.TotalMilliseconds / Math.Max(1, processed):F1} ms/frame");
        Console.WriteLine($"written: {output}");
        return processed;
    }

    /// <summary>
    /// Builds a calibration from four hand-picked playfield corners and writes it next to a preview
    /// (<c>calib.jpg</c>): the table model drawn back onto the first frame, so a wrong corner shows
    /// as rods and goals off their real place.
    /// </summary>
    /// <param name="corners">"x,y" pixels in the order (0,0), (L,0), (L,W), (0,W) of the table model.</param>
    public static int Calibrate(string video, string calibPath, string tableConfig, string[] corners)
    {
        var points = new Point2f[corners.Length];
        for (var i = 0; i < corners.Length; i++)
        {
            var parts = corners[i].Split(',');
            if (parts.Length != 2
                || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            {
                Console.Error.WriteLine($"corner '{corners[i]}' is not x,y");
                return 1;
            }
            points[i] = new Point2f(x, y);
        }

        var table = TableModel.Load(tableConfig);
        using var source = new VideoFileFrameSource(video);
        using var frame = source.ReadFrames().FirstOrDefault();
        if (frame is null)
        {
            Console.Error.WriteLine($"{video} has no frames");
            return 1;
        }

        var calibration = TableCalibration.FromCorners(points, new Size(source.Width, source.Height), table);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(calibPath))!);
        calibration.Save(calibPath);

        DrawTableModel(frame.Image, calibration);
        var preview = Path.ChangeExtension(calibPath, ".jpg");
        Cv2.ImWrite(preview, frame.Image);
        Console.WriteLine($"written: {calibPath}, preview: {preview}");
        return 0;
    }

    /// <summary>Outline, goal mouths and rods of the table model, projected into the image.</summary>
    private static void DrawTableModel(Mat image, TableCalibration calibration)
    {
        var t = calibration.Table;
        var outline = new Scalar(0, 255, 255);
        var goal = new Scalar(0, 0, 255);
        var rod = new Scalar(255, 255, 255);
        Point Px(double x, double y)
        {
            var p = calibration.ToImage(new Point2d(x, y));
            return new Point((int)Math.Round(p.X), (int)Math.Round(p.Y));
        }

        Cv2.Polylines(image, [[Px(0, 0), Px(t.Length, 0), Px(t.Length, t.Width), Px(0, t.Width)]], true, outline, 2);
        var g0 = (t.Width - t.GoalWidth) / 2;
        var g1 = (t.Width + t.GoalWidth) / 2;
        Cv2.Line(image, Px(0, g0), Px(0, g1), goal, 5);
        Cv2.Line(image, Px(t.Length, g0), Px(t.Length, g1), goal, 5);
        foreach (var r in t.Rods)
        {
            Cv2.Line(image, Px(r.X, 0), Px(r.X, t.Width), rod, 1);
            // Figures at rest position: centred across the table.
            var first = (t.Width - (r.FigureCount - 1) * r.FigureSpacing) / 2;
            for (var i = 0; i < r.FigureCount; i++)
                Cv2.Circle(image, Px(r.X, first + i * r.FigureSpacing), 4, rod, -1);
        }
    }
}
