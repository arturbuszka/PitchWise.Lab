using System.Collections.Concurrent;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Host;

/// <summary>Gives every goal of a match its clip, <c>clips/goal-01.mp4</c> and so on, and lists them in <c>clips/clips.json</c>.</summary>
public sealed class GoalClips : IDisposable
{
    private readonly ClipWriter _writer;
    private readonly string _folder;
    private readonly ILogger _logger;
    private readonly Action<GoalClip>? _onClip;
    // The analysis adds goals while the encoding thread looks up earlier ones.
    private readonly ConcurrentDictionary<string, (int Number, GoalEntry Goal)> _goals = new();
    private readonly List<GoalClip> _clips = []; // the encoding thread's, until it has ended

    /// <param name="writer">This disposes it.</param>
    /// <param name="folder">The match's folder.</param>
    /// <param name="onClip">Gets each clip as soon as its file can be played. Called on the encoding thread.</param>
    public GoalClips(ClipWriter writer, string folder, ILogger logger, Action<GoalClip>? onClip = null)
    {
        (_writer, _folder, _logger, _onClip) = (writer, folder, logger, onClip);
        _writer.OnReady = Ready;
    }

    /// <summary>Every camera frame. Called on the camera thread.</summary>
    public void Add(VideoFrame frame) => _writer.Add(frame);

    /// <summary>New goals, in order, from one thread. Returns at once.</summary>
    public void Add(IReadOnlyList<GoalEntry> goals)
    {
        foreach (var goal in goals)
        {
            var number = _goals.Count + 1;
            var path = Path.Combine(_folder, AnalysisFolder.ClipsFolder, $"goal-{number:D2}.mp4");
            _goals[path] = (number, goal);
            _writer.Request(path, TimeSpan.FromSeconds(goal.Seconds));
        }
    }

    /// <summary>A missing clip is only a warning.</summary>
    private void Ready(ClipReport report)
    {
        var (number, goal) = _goals[report.Path];
        if (report.Error is not null)
        {
            _logger.LogWarning("Goal {Number} at {Seconds:F2} s has no clip: {Error}", number, goal.Seconds, report.Error);
            return;
        }
        var clip = new GoalClip(number, goal.Seconds, goal.Side, Path.GetFileName(report.Path),
            Math.Round(report.From.TotalSeconds, 3), Math.Round(report.To.TotalSeconds, 3));
        _clips.Add(clip);
        try
        {
            _onClip?.Invoke(clip);
        }
        catch (Exception e) // on this thread it would end the program, and the match with it
        {
            _logger.LogWarning(e, "The clip of goal {Number} is saved but was not passed on", number);
        }
    }

    /// <summary>The match is over, or the camera failed: waits for the clips and lists them.</summary>
    public void Dispose()
    {
        _writer.Dispose();
        if (!_goals.IsEmpty) _logger.LogInformation("Clips of {Clips} of {Goals} goals saved", _clips.Count, _goals.Count);
        if (_clips.Count == 0) return;
        try
        {
            GoalClip.SaveAll(Path.Combine(_folder, AnalysisFolder.ClipsFolder), [.. _clips.OrderBy(c => c.Goal)]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The list of the clips was not saved: {Error}", e.Message);
        }
    }
}
