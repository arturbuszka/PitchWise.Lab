using System.Text.Json;
using System.Text.Json.Serialization;
using PitchWise.Engine;

namespace PitchWise.Foosball;

/// <summary>One shot, see <see cref="ShotRule"/>.</summary>
/// <param name="Seconds">The kick: where the speed began to rise.</param>
/// <param name="PeakSeconds">Time of the highest speed, <paramref name="Kmh"/>.</param>
/// <param name="Figure">Index of the figure on its rod, 0-based from y = 0.</param>
public sealed record ShotEntry(double Seconds, double PeakSeconds, double Kmh, TableSide Side, RodRole Rod, int Figure,
    ShotOutcome Outcome);

/// <summary>One goal, see <see cref="GoalRule"/>.</summary>
/// <param name="Seconds">When the ball crossed the goal line.</param>
/// <param name="Side">The player who scored.</param>
/// <param name="Rod">The author's rod; null with no shot of the scorer just before (author unknown).</param>
/// <param name="Figure">Index of the author on its rod, 0-based from y = 0.</param>
public sealed record GoalEntry(double Seconds, TableSide Side, RodRole? Rod, int? Figure, double? ShotKmh);

public sealed record Score(int Left, int Right);

/// <summary>One player's match at a glance, gathered from the sections above for programs that show it (TV, App).</summary>
/// <param name="PossessionShare">Of the time the ball was visible, see <see cref="PossessionReport"/>.</param>
/// <param name="HalfShare">Of the time in the heatmap, the ball on this player's half: how much they were pressed.</param>
/// <param name="Nick">Null when nobody was chosen, and in results from before the nicks. See <see cref="MatchPlayers"/>.</param>
public sealed record PlayerSummary(int Goals, int Shots, int OnTarget, double? FastestKmh, double PossessionSeconds,
    double PossessionShare, double HalfShare, string? Nick = null);

public sealed record Players(PlayerSummary Left, PlayerSummary Right);

/// <param name="OnTarget">Of <paramref name="Count"/>, the ones that reached the goal mouth.</param>
/// <param name="FastestKmh">Null without a shot.</param>
public sealed record PlayerShots(int Count, int OnTarget, double? FastestKmh);

/// <summary>
/// What a foosball analysis writes to <c>result.json</c>: the match statistics, for programs that read
/// the analysis folder. Same conventions as football's <c>AnalysisResult</c> (snake_case, a schema version
/// to raise on a breaking change), but its own contract, since Foosball may not reference GameState.
/// </summary>
/// <param name="DurationSeconds">Analysed frames × frame interval.</param>
public sealed record FoosballResult(
    int SchemaVersion,
    double Fps,
    int Stride,
    double DurationSeconds,
    PossessionReport Possession,
    IReadOnlyList<ShotEntry> Shots,
    PlayerShots ShotsLeft,
    PlayerShots ShotsRight,
    IReadOnlyList<GoalEntry> Goals,
    Score Score,
    HeatmapReport Heatmap,
    Players Players)
{
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    /// <summary>
    /// Replays <paramref name="worldStatePath"/> through a fresh <see cref="FoosballMatch"/> with <paramref name="engine"/>.
    /// Replaying rather than collecting during the analysis means new thresholds need no new pass over the video.
    /// </summary>
    /// <param name="speed">The ball speed settings of the analysis (<c>tracker.json</c>), so shots read the overlay's km/h.</param>
    public static FoosballResult FromWorldState(string worldStatePath, EngineConfig engine, TableModel table,
        ShotOptions shot, GoalOptions goal, HeatmapOptions heatmap, BallSpeedOptions speed)
    {
        var (fps, stride) = ReadHeader(worldStatePath);
        var match = new FoosballMatch(engine, table, shot, goal, heatmap, speed);
        foreach (var observation in WorldStateReplay.ReadObservations(worldStatePath)) match.Add(observation);
        match.Finish();
        return match.Result(fps, stride);
    }

    /// <summary>The same statistics with the players' nicks.</summary>
    public FoosballResult WithPlayers(MatchPlayers players) => this with
    {
        Players = new Players(Players.Left with { Nick = players.Left }, Players.Right with { Nick = players.Right }),
    };

    /// <summary>The dump's first line, which <see cref="WorldStateReplay.ReadObservations"/> checks but does not return.</summary>
    private static (double Fps, int Stride) ReadHeader(string worldStatePath)
    {
        var line = File.ReadLines(worldStatePath).FirstOrDefault(l => l.Length > 0);
        if (line is not null)
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            if (root.TryGetProperty("type", out var type) && type.GetString() == "header")
                return (root.GetProperty("fps").GetDouble(), root.GetProperty("stride").GetInt32());
        }
        throw new InvalidDataException($"{worldStatePath} has no header line; it is not a world_state.jsonl.");
    }

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));

    public static FoosballResult Load(string path) =>
        JsonSerializer.Deserialize<FoosballResult>(File.ReadAllText(path), JsonOptions)
        ?? throw new InvalidDataException($"Empty {path}");
}
