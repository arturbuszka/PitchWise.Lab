using System.Globalization;
using System.Text.Json;

namespace PitchWise.Foosball.Host;

/// <param name="At">Local time of the shot.</param>
/// <param name="Nick">Null when nobody was chosen for that side.</param>
public sealed record RankedShot(TableSide Side, double Kmh, DateTime At, string? Nick = null);

/// <param name="Matches">Played this evening, won or not.</param>
public sealed record RankedPlayer(string Nick, int Wins, int Matches);

/// <summary>
/// The evening so far: the fastest shots of all its matches and who won the most. Read from the saved matches, so it
/// survives a restart of the program.
/// </summary>
/// <param name="Matches">Matches finished this evening.</param>
/// <param name="Fastest">Fastest first, at most as many as asked for.</param>
/// <param name="Winners">Most wins first, at most <see cref="WinnersSize"/>. Who has more goals at the end wins, however the match
/// ended; a draw is nobody's win.</param>
public sealed record EveningRanking(int Matches, IReadOnlyList<RankedShot> Fastest, IReadOnlyList<RankedPlayer> Winners)
{
    /// <summary>The TV has no room for more below the shots.</summary>
    public const int WinnersSize = 3;

    private const string FolderFormat = "yyyy-MM-dd_HH-mm-ss";

    public static EveningRanking Empty { get; } = new(0, [], []);

    /// <summary>The folder name of a match, which is also how the ranking knows when it was played.</summary>
    public static string FolderName(DateTime started) => started.ToString(FolderFormat, CultureInfo.InvariantCulture);

    /// <returns>False when a folder of this name is not a match.</returns>
    public static bool TryParseFolderName(string name, out DateTime started) =>
        DateTime.TryParseExact(name, FolderFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out started);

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
        var players = new Dictionary<string, RankedPlayer>(Nick.Comparer);
        foreach (var folder in Directory.EnumerateDirectories(matchesDirectory).Order(StringComparer.Ordinal)) // by time
        {
            if (!TryParseFolderName(Path.GetFileName(folder), out var started)
                || started < since || started > now) continue;
            var path = Path.Combine(folder, AnalysisFolder.ResultFile);
            if (!File.Exists(path)) continue;
            try
            {
                var result = FoosballResult.Load(path);
                // Null in a result from before the players' summary.
                var nicks = result.Players is { } p ? new MatchPlayers(p.Left.Nick, p.Right.Nick) : MatchPlayers.None;
                var shots = result.Shots.Select(s => new RankedShot(s.Side, s.Kmh, started.AddSeconds(s.Seconds), nicks.Of(s.Side)));
                ranking = ranking.With(shots, size) with { Matches = ranking.Matches + 1 };
                Count(players, nicks.Left, result.Score.Left > result.Score.Right);
                Count(players, nicks.Right, result.Score.Right > result.Score.Left);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                logger.LogWarning("Not in the evening's ranking, {Path} cannot be read: {Error}", path, e.Message);
            }
        }
        // With as many wins, the one who needed fewer matches is ahead.
        var winners = players.Values.Where(p => p.Wins > 0).OrderByDescending(p => p.Wins).ThenBy(p => p.Matches)
            .ThenBy(p => p.Nick, Nick.Comparer).Take(WinnersSize).ToList();
        return winners.Count == 0 ? ranking : ranking with { Winners = winners };
    }

    private static void Count(Dictionary<string, RankedPlayer> players, string? nick, bool won)
    {
        if (nick is null) return;
        var player = players.GetValueOrDefault(nick) ?? new RankedPlayer(nick, 0, 0);
        players[nick] = player with { Wins = player.Wins + (won ? 1 : 0), Matches = player.Matches + 1 };
    }

    public EveningRanking With(IEnumerable<RankedShot> shots, int size) =>
        this with { Fastest = [.. Fastest.Concat(shots).OrderByDescending(s => s.Kmh).ThenBy(s => s.At).Take(size)] };
}
