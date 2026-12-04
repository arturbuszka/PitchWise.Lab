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
    HeatmapReport Heatmap)
{
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    /// <summary>
    /// Replays <paramref name="worldStatePath"/> through a fresh engine with <paramref name="engine"/>.
    /// Replaying rather than collecting during the analysis means new thresholds need no new pass over the video.
    /// </summary>
    /// <param name="speed">The ball speed settings of the analysis (<c>tracker.json</c>), so shots read the overlay's km/h.</param>
    public static FoosballResult FromWorldState(string worldStatePath, EngineConfig engine, TableModel table,
        ShotOptions shot, GoalOptions goal, HeatmapOptions heatmap, BallSpeedOptions speed)
    {
        var stats = new PossessionStats(table);
        var shots = new ShotRule(shot, speed, table);
        // After the shot rule, so a goal finds the shot that crossed the line on the same frame.
        var goals = new GoalRule(goal, shots, table);
        var map = new BallHeatmap(heatmap, table);
        var replay = WorldStateReplay.Run(worldStatePath, [shots, goals], engine, state =>
        {
            stats.Add(state);
            map.Add(state);
        });
        var header = replay.Header;
        var frameSeconds = header.FrameStride / header.Fps;
        // From the rule rather than the replay's events: RuleEngine may drop events within its own cooldown.
        var list = shots.Shots.Select(s => new ShotEntry(s.StartSeconds, s.PeakSeconds, s.Kmh, s.Side,
            table.Rods[s.RodIndex].Role, FigureIdentity.FigureOf(s.FigureId), s.Outcome)).ToList();
        var goalList = goals.Goals.Select(g => new GoalEntry(g.Seconds, g.Scorer,
            g.RodIndex is int rod ? table.Rods[rod].Role : null,
            g.FigureId is int figure ? FigureIdentity.FigureOf(figure) : null, g.ShotKmh)).ToList();
        return new FoosballResult(CurrentSchemaVersion, header.Fps, header.FrameStride, replay.FramesReplayed * frameSeconds,
            stats.Report(frameSeconds), list, Totals(list, TableSide.Left), Totals(list, TableSide.Right),
            goalList, new Score(goalList.Count(g => g.Side == TableSide.Left), goalList.Count(g => g.Side == TableSide.Right)),
            map.Report(frameSeconds));
    }

    private static PlayerShots Totals(IReadOnlyList<ShotEntry> shots, TableSide side)
    {
        var own = shots.Where(s => s.Side == side).ToList();
        return new PlayerShots(own.Count, own.Count(s => s.Outcome == ShotOutcome.OnTarget), own.Count > 0 ? own.Max(s => s.Kmh) : null);
    }

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));

    public static FoosballResult Load(string path) =>
        JsonSerializer.Deserialize<FoosballResult>(File.ReadAllText(path), JsonOptions)
        ?? throw new InvalidDataException($"Empty {path}");
}
