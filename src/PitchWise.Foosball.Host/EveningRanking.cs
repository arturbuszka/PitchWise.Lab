using System.Globalization;
using System.Text.Json;

namespace PitchWise.Foosball.Host;

/// <param name="At">Local time of the shot.</param>
public sealed record RankedShot(TableSide Side, double Kmh, DateTime At);

/// <summary>
/// The evening so far: the fastest shots of all its matches. Without players (step 6.4) a shot only has its side
/// of the table. Read from the saved matches, so it survives a restart of the program.
/// </summary>
/// <param name="Matches">Matches finished this evening.</param>
/// <param name="Fastest">Fastest first, at most as many as asked for.</param>
public sealed record EveningRanking(int Matches, IReadOnlyList<RankedShot> Fastest)
{
    private const string FolderFormat = "yyyy-MM-dd_HH-mm-ss";

    public static EveningRanking Empty { get; } = new(0, []);

    /// <summary>The folder name of a match, which is also how the ranking knows when it was played.</summary>
    public static string FolderName(DateTime started) => started.ToString(FolderFormat, CultureInfo.InvariantCulture);

    /// <summary>A bar's evening runs past midnight, so it begins at <paramref name="startHour"/>, not at 0:00.</summary>
    public static DateTime EveningStart(DateTime now, int startHour)
    {
        var start = now.Date.AddHours(startHour);
        return now < start ? start.AddDays(-1) : start;
    }

    /// <summary>
    /// Reads the results of this evening's matches. A folder without <c>result.json</c>, a match the camera broke off,
    /// does not count; one that cannot be read is left out with a warning, since a ranking is not worth stopping a match.
    /// </summary>
    public static EveningRanking Load(string matchesDirectory, DateTime now, int startHour, int size, ILogger logger)
    {
        if (!Directory.Exists(matchesDirectory)) return Empty;
        var since = EveningStart(now, startHour);
        var ranking = Empty;
        foreach (var folder in Directory.EnumerateDirectories(matchesDirectory))
        {
            if (!DateTime.TryParseExact(Path.GetFileName(folder), FolderFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var started)
                || started < since || started > now) continue;
            var path = Path.Combine(folder, AnalysisFolder.ResultFile);
            if (!File.Exists(path)) continue;
            try
            {
                var shots = FoosballResult.Load(path).Shots.Select(s => new RankedShot(s.Side, s.Kmh, started.AddSeconds(s.Seconds)));
                ranking = ranking.With(shots, size) with { Matches = ranking.Matches + 1 };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                logger.LogWarning("Not in the evening's ranking, {Path} cannot be read: {Error}", path, e.Message);
            }
        }
        return ranking;
    }

    public EveningRanking With(IEnumerable<RankedShot> shots, int size) =>
        this with { Fastest = [.. Fastest.Concat(shots).OrderByDescending(s => s.Kmh).ThenBy(s => s.At).Take(size)] };
}
