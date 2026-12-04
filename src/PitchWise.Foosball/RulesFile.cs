using System.Text.Json;
using System.Text.Json.Serialization;

namespace PitchWise.Foosball;

/// <summary>
/// <c>rules.json</c> as a whole. Every section is read through it, because a misspelt key must fail and so
/// each section's loader has to know the others are not typos.
/// </summary>
internal sealed record RulesFile(
    [property: JsonRequired] ShotOptions Shot,
    [property: JsonRequired] GoalOptions Goal,
    [property: JsonRequired] HeatmapOptions Heatmap)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // A misspelt key would silently drop a threshold.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static RulesFile Load(string path) =>
        JsonSerializer.Deserialize<RulesFile>(File.ReadAllText(path), JsonOptions)
        ?? throw new InvalidDataException($"Empty rules config {path}");
}
