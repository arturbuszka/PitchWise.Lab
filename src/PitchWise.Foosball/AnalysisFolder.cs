using System.Text.Json;

namespace PitchWise.Foosball;

/// <summary>
/// The folder <c>foosball analyze</c> writes. It carries copies of every config it was made with, so it
/// can be opened later without the repo and still describes exactly that run; only the recording,
/// too large to copy, is referenced by path.
/// </summary>
public sealed record AnalysisFolder(string Video)
{
    public const string SessionFile = "session.json";
    public const string WorldStateFile = "world_state.jsonl";
    /// <summary>Statistics from <see cref="WorldStateFile"/>, see <see cref="FoosballResult"/>.</summary>
    public const string ResultFile = "result.json";
    /// <summary>The recording with the overlay, for watching outside the App; optional, the App draws its own.</summary>
    public const string RenderFile = "render.mp4";
    /// <summary>The ball heatmap of <see cref="ResultFile"/> as a picture of the field from above.</summary>
    public const string HeatmapFile = "heatmap.png";
    /// <summary>The recording of a live match, which lies in its folder; a recording analysed later stays where it was.</summary>
    public const string RecordingFile = "match.avi";
    /// <summary>In a live match's folder: a video of each goal and <see cref="ClipsFile"/>.</summary>
    public const string ClipsFolder = "clips";
    /// <summary>The list of the videos, see <see cref="GoalClip"/>.</summary>
    public const string ClipsFile = "clips.json";
    /// <summary>Who played a live match, see <see cref="MatchPlayers"/>; an analysed recording has none.</summary>
    public const string PlayersFile = "players.json";
    public const string CalibrationFile = "calibration.json";
    public const string TableFile = "table.json";
    public const string EngineFile = "engine.json";
    public const string TrackerFile = "tracker.json";
    public const string RulesFile = "rules.json";

    /// <summary>Where the analysis of a recording goes by default: beside it, as <c>film.foosball/</c>.</summary>
    public static string ForVideo(string video) => Path.ChangeExtension(Path.GetFullPath(video), ".foosball");

    /// <summary>Where <c>foosball calibrate</c> puts a recording's calibration by convention: <c>film.calib.json</c>.</summary>
    public static string CalibrationForVideo(string video) => Path.ChangeExtension(Path.GetFullPath(video), ".calib.json");

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public void Save(string folder) =>
        File.WriteAllText(Path.Combine(folder, SessionFile), JsonSerializer.Serialize(this, JsonOptions));

    public static AnalysisFolder Load(string folder)
    {
        var path = Path.Combine(folder, SessionFile);
        if (!File.Exists(path))
            throw new FileNotFoundException($"{folder} is not a foosball analysis: no {SessionFile}", path);
        return JsonSerializer.Deserialize<AnalysisFolder>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Empty {path}");
    }
}
