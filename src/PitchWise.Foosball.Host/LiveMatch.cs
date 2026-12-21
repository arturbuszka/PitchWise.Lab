using PitchWise.Foosball.Vision.Analysis;
using PitchWise.Foosball.Vision.Detection;
using PitchWise.Foosball.Vision.Frames;
using PitchWise.Foosball.Vision.Tracking;

namespace PitchWise.Foosball.Host;

public enum MatchEnd { GoalsReached, TimeUp, Stopped, SourceEnded }

/// <summary>From a frame's capture to its shots and goals being counted, in milliseconds.</summary>
public sealed record Latency(double P50, double P99, double Max);

/// <param name="Dropped">Frames left out because the analysis was behind.</param>
/// <param name="Latency">Null without a single frame.</param>
/// <param name="Recording">Null when the match was not recorded.</param>
public sealed record MatchReport(MatchEnd End, FoosballResult Result, AnalysisSummary Summary, long Dropped, Latency? Latency,
    RecordingReport? Recording);

/// <summary>Plays one match from a camera: counts it as it runs, ends it by the rules of <see cref="LiveOptions"/> and writes its folder.</summary>
public sealed class LiveMatch(LiveOptions options, AnalysisConfigs configs, ILogger logger)
{
    /// <summary>
    /// Blocks until the match ends. Frames already on their way to the analysis then still count, so
    /// <c>result.json</c> and <c>world_state.jsonl</c> cover the same frames.
    /// </summary>
    /// <param name="camera">Disposed at the end.</param>
    /// <param name="folder">Laid out as by <c>foosball analyze</c>, without <c>render.mp4</c>, with <c>match.avi</c> when recording.</param>
    /// <param name="video">The recording played instead of the camera, for <c>session.json</c> when the match itself has none; null for the camera.</param>
    /// <param name="stop">Ends the match early; it is still saved.</param>
    /// <exception cref="IOException">The camera failed. <c>world_state.jsonl</c> stays, up to that moment.</exception>
    public MatchReport Play(IFrameSource camera, IFoosballDetector detector, string folder, string? video, CancellationToken stop)
    {
        using var source = new LiveFrameSource(camera, options.Stride, options.QueueLength);
        var table = TableModel.Load(configs.Table);
        var match = new FoosballMatch(FoosballEngineConfig.Load(configs.Engine, table), table, ShotOptions.Load(configs.Rules),
            GoalOptions.Load(configs.Rules), HeatmapOptions.Load(configs.Rules), TrackerOptions.Load(configs.Tracker).Speed);
        Directory.CreateDirectory(folder);
        var recording = Path.Combine(folder, AnalysisFolder.RecordingFile);
        using var recorder = options.Record ? new MatchRecorder(recording, source.Fps, options.RecordQueueLength) : null;
        source.OnFrame = recorder is null ? null : recorder.Add;

        var warned = false;
        MatchEnd? end = null;
        var delays = new List<double>();
        using var stopping = stop.Register(source.Stop);
        var summary = FoosballAnalysis.Run(source, null, Path.Combine(folder, AnalysisFolder.WorldStateFile), configs, detector,
            options.Stride, readAhead: 1, onObservation: (observation, capturedAt) =>
            {
                Log(match.Add(observation), match.Score);
                if (capturedAt is { } at) delays.Add((VideoFrame.MonotonicNow - at).TotalMilliseconds);

                if (!warned && recorder?.Error is { } error)
                {
                    warned = true;
                    logger.LogWarning("The recording failed, the match goes on without it: {Error}", error);
                }

                if (end is not null) return;
                if (options.GoalsToWin > 0 && Math.Max(match.Score.Left, match.Score.Right) >= options.GoalsToWin)
                    end = MatchEnd.GoalsReached;
                else if (observation.TimestampSeconds >= options.MaxMinutes * 60)
                    end = MatchEnd.TimeUp;
                if (end is not null) source.Stop();
            });
        Log(match.Finish(), match.Score);

        var result = match.Result(source.Fps, options.Stride);
        var recorded = recorder?.Finish();
        // A broken recording is not worth opening with the match, so then there is no session.json.
        FoosballAnalysis.SaveFolder(folder, configs, result, recorded is { Error: null } ? recording : video);
        return new MatchReport(end ?? (stop.IsCancellationRequested ? MatchEnd.Stopped : MatchEnd.SourceEnded),
            result, summary, source.Dropped, Summarise(delays), recorded);
    }

    private void Log(MatchUpdate update, Score score)
    {
        foreach (var s in update.Shots)
            logger.LogInformation("{Seconds:F2} s: shot {Side} {Rod}, {Kmh:F1} km/h, {Outcome}", s.Seconds, s.Side, s.Rod, s.Kmh, s.Outcome);
        foreach (var g in update.Goals)
            logger.LogInformation("{Seconds:F2} s: GOAL {Side} {Rod}, score {Left}:{Right}", g.Seconds, g.Side,
                g.Rod?.ToString() ?? "(author unknown)", score.Left, score.Right);
    }

    private static Latency? Summarise(List<double> delays)
    {
        if (delays.Count == 0) return null;
        delays.Sort();
        return new Latency(delays[(int)(0.5 * (delays.Count - 1))], delays[(int)(0.99 * (delays.Count - 1))], delays[^1]);
    }
}
