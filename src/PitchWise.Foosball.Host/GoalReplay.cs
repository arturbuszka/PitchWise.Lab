namespace PitchWise.Foosball.Host;

/// <summary>What the TV plays after a goal: a part of the goal's clip, slowed down.</summary>
/// <param name="Url">Of the clip, relative to the TV page. Every goal has its own, so a new one means a new replay.</param>
/// <param name="From">Where in the file to begin, in seconds.</param>
/// <param name="To">Where to end; at most the end of the file.</param>
/// <param name="Speed">1 is as fast as it happened.</param>
/// <param name="Side">The player who scored.</param>
public sealed record GoalReplay(string Url, double From, double To, double Speed, TableSide Side)
{
    /// <param name="match">Name of the match's folder.</param>
    public static GoalReplay Of(GoalClip clip, string match, LiveOptions options)
    {
        // The match may have begun just before the goal, or ended just after it.
        var from = Math.Max(clip.FromSeconds, clip.Seconds - options.ReplaySecondsBefore);
        var to = Math.Min(clip.ToSeconds, clip.Seconds + options.ReplaySecondsAfter);
        return new(ClipFiles.Url(match, clip.Goal), Math.Round(from - clip.FromSeconds, 3), Math.Round(to - clip.FromSeconds, 3),
            options.ReplaySpeed, clip.Side);
    }
}
