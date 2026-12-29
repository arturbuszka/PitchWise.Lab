using System.Text.Json;
using System.Text.Json.Serialization;

namespace PitchWise.Foosball;

/// <summary>
/// The video of one goal of a live match. Listed in a file of its own beside the videos, since <c>result.json</c> is made anew by
/// <c>foosball stats</c>, which knows nothing of them. A goal whose video failed is not in the list.
/// </summary>
/// <param name="Goal">Which goal of the match as it was played, from 1.</param>
/// <param name="Seconds">When the ball crossed the goal line, as match time like the other two.</param>
/// <param name="Side">The player who scored.</param>
/// <param name="File">Name of the video, in the same folder as the list.</param>
/// <param name="FromSeconds">First frame of the video.</param>
/// <param name="ToSeconds">Last frame of the video.</param>
public sealed record GoalClip(int Goal, double Seconds, TableSide Side, string File, double FromSeconds, double ToSeconds)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static void SaveAll(string folder, IReadOnlyList<GoalClip> clips) =>
        System.IO.File.WriteAllText(Path.Combine(folder, AnalysisFolder.ClipsFile), JsonSerializer.Serialize(clips, JsonOptions));

    /// <returns>Empty when the match has none.</returns>
    public static IReadOnlyList<GoalClip> LoadAll(string folder)
    {
        var path = Path.Combine(folder, AnalysisFolder.ClipsFile);
        if (!System.IO.File.Exists(path)) return [];
        return JsonSerializer.Deserialize<List<GoalClip>>(System.IO.File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Empty {path}");
    }
}
