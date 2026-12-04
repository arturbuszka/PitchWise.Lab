using System.Text.Json;
using OpenCvSharp;
using PitchWise.Engine;
using PitchWise.Foosball;
using PitchWise.Foosball.Vision.Calibration;
using PitchWise.Foosball.Vision.Tracking;

namespace PitchWise.App.Core.Foosball;

/// <summary>
/// One opened foosball analysis: what the engine was fed per frame and what it made of it, in time order.
/// </summary>
/// <remarks>
/// The ball shown is the engine's, replayed from <c>world_state.jsonl</c> with the folder's own engine
/// config, so the picture matches what statistics will see rather than what the tracker drew.
/// </remarks>
public sealed class FoosballSession
{
    private readonly double[] _times;

    private FoosballSession(string videoPath, HeightProjection projection, TrackerOptions tracker,
        IReadOnlyList<FrameObservation> observations, IReadOnlyList<BallState> balls, IReadOnlyList<double?> speeds,
        FoosballResult? result)
    {
        Result = result;
        VideoPath = videoPath;
        Projection = projection;
        Tracker = tracker;
        Observations = observations;
        Balls = balls;
        Speeds = speeds;
        _times = observations.Select(o => o.TimestampSeconds).ToArray();
    }

    public string VideoPath { get; }
    public HeightProjection Projection { get; }
    public TrackerOptions Tracker { get; }
    public IReadOnlyList<FrameObservation> Observations { get; }

    /// <summary>The engine's ball, one per observation.</summary>
    public IReadOnlyList<BallState> Balls { get; }

    /// <summary>Ball speed in km/h as <see cref="BallSpeedMeter"/> gives it, one per observation; null when unknown.</summary>
    public IReadOnlyList<double?> Speeds { get; }

    public TableModel Table => Projection.Table;

    /// <summary>
    /// The match statistics from <c>result.json</c>; null when the folder has none, or one from before step 4.6
    /// without the heatmap and player summary (<c>foosball stats</c> brings it up to date).
    /// </summary>
    public FoosballResult? Result { get; }

    /// <param name="imageSize">Size of the recording's frames, which the calibration must have been made for.</param>
    public static FoosballSession Open(string folder, Size imageSize)
    {
        var info = AnalysisFolder.Load(folder);
        string In(string name) => Path.Combine(folder, name);

        var table = TableModel.Load(In(AnalysisFolder.TableFile));
        var tracker = TrackerOptions.Load(In(AnalysisFolder.TrackerFile));
        var calibration = TableCalibration.Load(In(AnalysisFolder.CalibrationFile), imageSize, table);
        var engine = FoosballEngineConfig.Load(In(AnalysisFolder.EngineFile), table);

        var observations = WorldStateReplay.ReadObservations(In(AnalysisFolder.WorldStateFile)).ToList();
        var builder = new WorldStateBuilder(engine);
        var balls = observations.Select(o => builder.Add(o).Ball).ToList();
        var meter = new BallSpeedMeter(tracker.Speed);
        var speeds = balls.Select((b, i) => meter.Step(b, observations[i].TimestampSeconds)).ToList();
        return new FoosballSession(info.Video, new HeightProjection(calibration, tracker), tracker, observations, balls, speeds,
            LoadResult(In(AnalysisFolder.ResultFile)));
    }

    private static FoosballResult? LoadResult(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var result = FoosballResult.Load(path);
            // Missing sections deserialize as null despite the non-nullable types.
            return result.Heatmap is not null && result.Players is not null ? result : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The observation closest in time, or -1 when there are none. By time, not frame number, because
    /// seeking in a video lands near the requested frame and only its timestamp says which one it is.
    /// </summary>
    public int IndexAt(TimeSpan time)
    {
        if (_times.Length == 0) return -1;
        var i = Array.BinarySearch(_times, time.TotalSeconds);
        if (i >= 0) return i;
        i = ~i;
        if (i == 0) return 0;
        if (i == _times.Length) return _times.Length - 1;
        return time.TotalSeconds - _times[i - 1] <= _times[i] - time.TotalSeconds ? i - 1 : i;
    }
}
