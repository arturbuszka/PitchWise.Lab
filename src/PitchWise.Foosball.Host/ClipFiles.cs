namespace PitchWise.Foosball.Host;

/// <summary>
/// The only files of the matches a page can get: the goals' clips. An address holds just the match's time and the goal's
/// number, and the path is made anew from those two, so no address leads to a recording, the nicks or out of the folder.
/// </summary>
public static class ClipFiles
{
    public const string Route = "/clips/{match}/{goal:int}";

    /// <summary>Relative, so it works under any address of the page.</summary>
    public static string Url(string match, int goal) => $"clips/{match}/{goal}";

    public static string Name(int goal) => $"goal-{goal:D2}.mp4";

    /// <returns>The full path, or null when there is no such clip.</returns>
    public static string? Find(string matchesDirectory, string match, int goal)
    {
        if (goal < 1 || !EveningRanking.TryParseFolderName(match, out var started)) return null;
        var path = Path.GetFullPath(Path.Combine(matchesDirectory, EveningRanking.FolderName(started), AnalysisFolder.ClipsFolder, Name(goal)));
        return File.Exists(path) ? path : null;
    }
}
