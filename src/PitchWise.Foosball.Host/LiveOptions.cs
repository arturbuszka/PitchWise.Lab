using System.Text.Json;
using System.Text.Json.Serialization;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Host;

/// <summary>How a live match is run, read from <c>configs/foosball/live.json</c>. Relative paths resolve against the working directory.</summary>
/// <param name="Stride">Analyse every Nth camera frame.</param>
/// <param name="QueueLength">Frames waiting for the analysis at most; beyond that the oldest is dropped.</param>
/// <param name="GoalsToWin">The match ends when a player has this many goals; 0 means no limit.</param>
/// <param name="MaxMinutes">The match ends after this long, whatever the score.</param>
/// <param name="MatchesDirectory">Each match gets its own folder in here.</param>
/// <param name="Record">Record every camera frame of the match; needs ffmpeg.</param>
/// <param name="RecordQueueLength">Frames waiting to be written at most; beyond that new ones are lost from the recording.</param>
/// <param name="Clips">Save a video of each goal; needs ffmpeg.</param>
/// <param name="ClipSecondsBefore">A clip begins this long before the ball crosses the goal line.</param>
/// <param name="ClipSecondsAfter">It ends this long after, or with the match.</param>
/// <param name="ClipEncoder">Name of ffmpeg's encoder for them.</param>
/// <param name="Replay">Show each goal's clip on the TV, slowed down; needs <paramref name="Clips"/>.</param>
/// <param name="ReplaySecondsBefore">The replay begins this long before the ball crosses the goal line, or with the clip.</param>
/// <param name="ReplaySecondsAfter">It ends this long after, or with the clip.</param>
/// <param name="ReplaySpeed">1 is as fast as it happened.</param>
/// <param name="Calibration">The table's calibration in the camera's picture, from <c>foosball calibrate</c>.</param>
/// <param name="Url">Where the pages are served. Anyone who can open them can start and end matches and change the players.</param>
/// <param name="EveningStartHour">The evening's ranking runs from this hour to the same hour of the next day.</param>
/// <param name="RankingSize">Shots in the evening's ranking.</param>
public sealed record LiveOptions(
    [property: JsonRequired] int Stride,
    [property: JsonRequired] int QueueLength,
    [property: JsonRequired] int GoalsToWin,
    [property: JsonRequired] double MaxMinutes,
    [property: JsonRequired] string MatchesDirectory,
    [property: JsonRequired] bool Record,
    [property: JsonRequired] int RecordQueueLength,
    [property: JsonRequired] bool Clips,
    [property: JsonRequired] double ClipSecondsBefore,
    [property: JsonRequired] double ClipSecondsAfter,
    [property: JsonRequired] string ClipEncoder,
    [property: JsonRequired] int ClipBitrateKbps,
    [property: JsonRequired] bool Replay,
    [property: JsonRequired] double ReplaySecondsBefore,
    [property: JsonRequired] double ReplaySecondsAfter,
    [property: JsonRequired] double ReplaySpeed,
    [property: JsonRequired] string Calibration,
    [property: JsonRequired] string Url,
    [property: JsonRequired] int EveningStartHour,
    [property: JsonRequired] int RankingSize)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    [JsonIgnore]
    public ClipOptions Clip => new(TimeSpan.FromSeconds(ClipSecondsBefore), TimeSpan.FromSeconds(ClipSecondsAfter), ClipEncoder, ClipBitrateKbps);

    public static LiveOptions Load(string path)
    {
        var options = JsonSerializer.Deserialize<LiveOptions>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Empty live config {path}");
        if (options.Stride < 1 || options.QueueLength < 1 || options.RecordQueueLength < 1)
            throw new InvalidDataException($"{path}: stride, queueLength and recordQueueLength must be at least 1");
        if (options.GoalsToWin < 0 || options.MaxMinutes <= 0)
            throw new InvalidDataException($"{path}: goalsToWin must not be negative and maxMinutes must be positive");
        // The clip's frames wait in memory, about 30 MB a second.
        if (options.ClipSecondsBefore is not (>= 0 and <= 30) || options.ClipSecondsAfter is not (>= 0 and <= 30)
            || options.ClipSecondsBefore + options.ClipSecondsAfter <= 0)
            throw new InvalidDataException($"{path}: clipSecondsBefore and clipSecondsAfter must be 0 to 30 and not both 0");
        if (string.IsNullOrWhiteSpace(options.ClipEncoder) || options.ClipBitrateKbps < 1)
            throw new InvalidDataException($"{path}: clipEncoder must not be empty and clipBitrateKbps must be at least 1");
        if (options.ReplaySecondsBefore < 0 || options.ReplaySecondsAfter < 0 || options.ReplaySecondsBefore + options.ReplaySecondsAfter <= 0)
            throw new InvalidDataException($"{path}: replaySecondsBefore and replaySecondsAfter must not be negative and not both 0");
        // Browsers do not play much slower than a tenth.
        if (options.ReplaySpeed is not (>= 0.1 and <= 1))
            throw new InvalidDataException($"{path}: replaySpeed must be 0.1 to 1");
        if (string.IsNullOrWhiteSpace(options.MatchesDirectory) || string.IsNullOrWhiteSpace(options.Calibration))
            throw new InvalidDataException($"{path}: matchesDirectory and calibration must not be empty");
        if (!options.Url.StartsWith("http://", StringComparison.Ordinal))
            throw new InvalidDataException($"{path}: url must start with http://");
        if (options.EveningStartHour is < 0 or > 23 || options.RankingSize < 1)
            throw new InvalidDataException($"{path}: eveningStartHour must be 0 to 23 and rankingSize at least 1");
        return options;
    }
}
