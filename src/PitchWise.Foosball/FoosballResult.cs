using System.Text.Json;
using System.Text.Json.Serialization;
using PitchWise.Engine;

namespace PitchWise.Foosball;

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
    PossessionReport Possession)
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
    public static FoosballResult FromWorldState(string worldStatePath, EngineConfig engine, TableModel table)
    {
        var stats = new PossessionStats(table);
        var replay = WorldStateReplay.Run(worldStatePath, [], engine, stats.Add);
        var header = replay.Header;
        var frameSeconds = header.FrameStride / header.Fps;
        return new FoosballResult(CurrentSchemaVersion, header.Fps, header.FrameStride, replay.FramesReplayed * frameSeconds,
            stats.Report(frameSeconds));
    }

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));

    public static FoosballResult Load(string path) =>
        JsonSerializer.Deserialize<FoosballResult>(File.ReadAllText(path), JsonOptions)
        ?? throw new InvalidDataException($"Empty {path}");
}
