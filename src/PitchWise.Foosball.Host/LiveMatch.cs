using PitchWise.Foosball.Vision.Analysis;
using PitchWise.Foosball.Vision.Detection;
using PitchWise.Foosball.Vision.Frames;
using PitchWise.Foosball.Vision.Tracking;

namespace PitchWise.Foosball.Host;

public enum MatchEnd { GoalsReached, TimeUp, Stopped, SourceEnded }

/// <param name="Dropped">Frames left out because the analysis was behind.</param>
/// <param name="Latency">From a frame's capture to its shots and goals being counted; null without a single frame.</param>
/// <param name="Recording">Null when the match was not recorded.</param>
/// <param name="Camera">How the camera and its thread kept up.</param>
public sealed record MatchReport(MatchEnd End, FoosballResult Result, AnalysisSummary Summary, long Dropped, Spread? Latency,
    RecordingReport? Recording, CameraReport Camera);

/// <summary>Plays one match from a camera: counts it as it runs, ends it by the rules of <see cref="LiveOptions"/> and writes its folder.</summary>
public sealed class LiveMatch(LiveOptions options, AnalysisConfigs configs, ILogger logger)
{
    /// <summary>
    /// Blocks until the match ends. Frames already on their way to the analysis then still count, so
    /// <c>result.json</c> and <c>world_state.jsonl</c> cover the same frames.
    /// </summary>
    /// <param name="camera">Disposed at the end.</param>
    /// <param name="gapPeriods">From <c>camera.json</c>: a longer gap between camera frames holds lost ones.</param>
    /// <param name="folder">Laid out as by <c>foosball analyze</c>, without <c>render.mp4</c>, with <c>match.avi</c> when recording and <c>clips/</c> after goals.</param>
    /// <param name="video">The recording played instead of the camera, for <c>session.json</c> when the match itself has none; null for the camera.</param>
    /// <param name="stop">Ends the match early; it is still saved.</param>
    /// <param name="onUpdate">Gets new shots and goals with the score and the capture time of the frame that decided them (null at the
    /// end of the match). Called on the analysis thread, so it must be quick and must not throw.</param>
    /// <param name="players">Who is playing. Asked again at the end, so a nick chosen during the match still counts; must be quick
    /// and must not throw.</param>
    /// <param name="onClip">Gets the clip of a goal as soon as it can be played, seconds after the goal and always before this returns
    /// or throws. Called on a thread of its own.</param>
    /// <param name="onEnd">Called once the last shots and goals are counted, before the recording, the clips and the statistics are
    /// finished, which takes seconds. Not called when the camera failed. On the thread of the caller; must be quick and must not throw.</param>
    /// <exception cref="IOException">The camera failed. <c>world_state.jsonl</c> stays, up to that moment.</exception>
    public MatchReport Play(IFrameSource camera, double gapPeriods, IFoosballDetector detector, string folder, string? video, CancellationToken stop,
        Action<MatchUpdate, Score, TimeSpan?>? onUpdate = null, Func<MatchPlayers>? players = null,
        Action<GoalClip>? onClip = null, Action? onEnd = null)
    {
        using var source = new LiveFrameSource(camera, options.Stride, options.QueueLength, gapPeriods);
        var table = TableModel.Load(configs.Table);
        var match = new FoosballMatch(FoosballEngineConfig.Load(configs.Engine, table), table, ShotOptions.Load(configs.Rules),
            GoalOptions.Load(configs.Rules), HeatmapOptions.Load(configs.Rules), TrackerOptions.Load(configs.Tracker).Speed);
        Directory.CreateDirectory(folder);
        SavePlayers(folder, players?.Invoke()); // already now, in case the program does not live to the end
        var recording = Path.Combine(folder, AnalysisFolder.RecordingFile);
        using var recorder = options.Record ? new MatchRecorder(recording, source.Fps, options.RecordQueueLength) : null;
        // Disposed once the match is saved, and also when the camera fails: goals scored by then keep their clips.
        using var clips = options.Clips ? new GoalClips(new ClipWriter(source.Fps, options.Clip), folder, logger, onClip) : null;
        source.OnFrame = frame =>
        {
            recorder?.Add(frame);
            clips?.Add(frame);
        };

        var warned = false;
        MatchEnd? end = null;
        var delays = new List<double>();
        using var stopping = stop.Register(source.Stop);
        AnalysisSummary summary;
        MatchPlayers? played;
        try
        {
            summary = FoosballAnalysis.Run(source, null, Path.Combine(folder, AnalysisFolder.WorldStateFile), configs, detector,
                options.Stride, readAhead: 1, onObservation: (observation, capturedAt) =>
                {
                    var update = match.Add(observation);
                    Log(update, match.Score);
                    if (update != MatchUpdate.Empty) onUpdate?.Invoke(update, match.Score, capturedAt);
                    clips?.Add(update.Goals);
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
        }
        finally
        {
            // Also when the camera failed: foosball stats can still make a result of such a match.
            played = players?.Invoke();
            SavePlayers(folder, played);
        }
        var last = match.Finish();
        Log(last, match.Score);
        if (last != MatchUpdate.Empty) onUpdate?.Invoke(last, match.Score, null);
        clips?.Add(last.Goals);
        onEnd?.Invoke();

        var result = match.Result(source.Fps, options.Stride).WithPlayers(played ?? MatchPlayers.None);
        var recorded = recorder?.Finish();
        // A broken recording is not worth opening with the match, so then there is no session.json.
        FoosballAnalysis.SaveFolder(folder, configs, result, recorded is { Error: null } ? recording : video);
        return new MatchReport(end ?? (stop.IsCancellationRequested ? MatchEnd.Stopped : MatchEnd.SourceEnded),
            result, summary, source.Dropped, Spread.Of(delays), recorded,
            source.CameraReport());
    }

    /// <summary>A nick that cannot be written is not worth stopping a match.</summary>
    private void SavePlayers(string folder, MatchPlayers? players)
    {
        try
        {
            players?.Save(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The players of {Folder} were not saved: {Error}", folder, e.Message);
        }
    }

    private void Log(MatchUpdate update, Score score)
    {
        foreach (var s in update.Shots)
            logger.LogInformation("{Seconds:F2} s: shot {Side} {Rod}, {Kmh:F1} km/h, {Outcome}", s.Seconds, s.Side, s.Rod, s.Kmh, s.Outcome);
        foreach (var g in update.Goals)
            logger.LogInformation("{Seconds:F2} s: GOAL {Side} {Rod}, score {Left}:{Right}", g.Seconds, g.Side,
                g.Rod?.ToString() ?? "(author unknown)", score.Left, score.Right);
    }
}
