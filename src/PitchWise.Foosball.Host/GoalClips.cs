using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Host;

/// <summary>Gives every goal of a match its clip, <c>clips/goal-01.mp4</c> and so on, and lists them in <c>clips/clips.json</c>.</summary>
/// <param name="writer">This disposes it.</param>
/// <param name="folder">The match's folder.</param>
public sealed class GoalClips(ClipWriter writer, string folder, ILogger logger) : IDisposable
{
    private readonly Dictionary<string, (int Number, GoalEntry Goal)> _goals = [];

    /// <summary>Every camera frame. Called on the camera thread.</summary>
    public void Add(VideoFrame frame) => writer.Add(frame);

    /// <summary>New goals, in order, from one thread. Returns at once.</summary>
    public void Add(IReadOnlyList<GoalEntry> goals)
    {
        foreach (var goal in goals)
        {
            var number = _goals.Count + 1;
            var path = Path.Combine(folder, AnalysisFolder.ClipsFolder, $"goal-{number:D2}.mp4");
            _goals.Add(path, (number, goal));
            writer.Request(path, TimeSpan.FromSeconds(goal.Seconds));
        }
    }

    /// <summary>The match is over, or the camera failed: waits for the clips and lists them. A missing clip is only a warning.</summary>
    public void Dispose()
    {
        var clips = new List<GoalClip>();
        foreach (var report in writer.Finish())
        {
            var (number, goal) = _goals[report.Path];
            if (report.Error is null)
                clips.Add(new GoalClip(number, goal.Seconds, goal.Side, Path.GetFileName(report.Path),
                    Math.Round(report.From.TotalSeconds, 3), Math.Round(report.To.TotalSeconds, 3)));
            else
                logger.LogWarning("Goal {Number} at {Seconds:F2} s has no clip: {Error}", number, goal.Seconds, report.Error);
        }
        writer.Dispose();
        if (_goals.Count > 0) logger.LogInformation("Clips of {Clips} of {Goals} goals saved", clips.Count, _goals.Count);
        if (clips.Count == 0) return;
        try
        {
            GoalClip.SaveAll(Path.Combine(folder, AnalysisFolder.ClipsFolder), [.. clips.OrderBy(c => c.Goal)]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The list of the clips was not saved: {Error}", e.Message);
        }
    }
}
