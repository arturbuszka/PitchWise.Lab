using System.Text.Json;

namespace PitchWise.Foosball;

/// <summary>
/// Who played on which side of the table, by nick; null where nobody was chosen. Kept in the match's folder in a file
/// of its own, because <c>result.json</c> is made anew from <c>world_state.jsonl</c>, which knows only the sides.
/// </summary>
public sealed record MatchPlayers(string? Left, string? Right)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static MatchPlayers None { get; } = new(null, null);

    public string? Of(TableSide side) => side == TableSide.Left ? Left : Right;

    public void Save(string folder) =>
        File.WriteAllText(Path.Combine(folder, AnalysisFolder.PlayersFile), JsonSerializer.Serialize(this, JsonOptions));

    /// <returns><see cref="None"/> without the file: a match from before the nicks, or an analysed recording.</returns>
    public static MatchPlayers Load(string folder)
    {
        var path = Path.Combine(folder, AnalysisFolder.PlayersFile);
        if (!File.Exists(path)) return None;
        return JsonSerializer.Deserialize<MatchPlayers>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Empty {path}");
    }
}
