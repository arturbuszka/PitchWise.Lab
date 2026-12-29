using Microsoft.Extensions.Logging.Abstractions;
using OpenCvSharp;
using PitchWise.Engine;
using PitchWise.Foosball.Host;
using PitchWise.Foosball.Vision.Analysis;
using PitchWise.Foosball.Vision.Detection;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

/// <summary>Whole matches of the Host, with a made-up camera and detector: the Left player scores every 3 seconds.</summary>
public sealed class LiveMatchTests : IDisposable
{
    private const int Stride = 2;

    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-live-").FullName;
    private readonly string _folder;
    private readonly AnalysisConfigs _configs;
    private readonly ScoringBall _detector = new();

    public LiveMatchTests()
    {
        _folder = Path.Combine(_dir, "match");
        var calibration = Path.Combine(_dir, "camera.calib.json");
        File.WriteAllText(calibration,
            """{ "imageWidth": 800, "imageHeight": 600, "corners": [[100,100],[700,100],[700,450],[100,450]] }""");
        _configs = AnalysisConfigs.FromDirectory(AppContext.BaseDirectory, calibration);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void EndsWhenAPlayerHasTheGoalsToWin()
    {
        var camera = new TableCamera(_detector);

        var report = Play(camera, goalsToWin: 2);

        Assert.Equal((MatchEnd.GoalsReached, new Score(2, 0)), (report.End, report.Result.Score));
        Assert.InRange(report.Result.DurationSeconds, 3.5, 4.5); // the second goal, not the camera's end
        Assert.True(camera.Disposed);
        Assert.NotNull(report.Latency);
        Assert.Equal(0, report.Camera.Dropped);
        Assert.InRange(report.Camera.Frames, 480, 600); // up to the second goal, and the few the camera is ahead
    }

    [Fact]
    public void EndsWhenTimeIsUpWithoutAGoalLimit()
    {
        var report = Play(new TableCamera(_detector), goalsToWin: 0, maxMinutes: 5 / 60.0);

        Assert.Equal((MatchEnd.TimeUp, new Score(2, 0)), (report.End, report.Result.Score));
        Assert.InRange(report.Result.DurationSeconds, 5, 5.2);
    }

    [Fact]
    public void AStoppedMatchIsSaved()
    {
        using var stop = new CancellationTokenSource();
        _detector.OnFrame = n => { if (n == 100) stop.Cancel(); };

        var report = Play(new TableCamera(_detector), stop: stop.Token);

        Assert.Equal((MatchEnd.Stopped, new Score(1, 0)), (report.End, report.Result.Score));
        Assert.InRange(report.Summary.Processed, 100, 110);
        Assert.True(File.Exists(Path.Combine(_folder, AnalysisFolder.ResultFile)));
    }

    [Fact]
    public void WritesTheFolderOfAnAnalysisAndItsFramesGiveTheSameScore()
    {
        var video = Path.Combine(_dir, "match.avi");

        var report = Play(new TableCamera(_detector, count: 600), video: video);

        Assert.Equal(MatchEnd.SourceEnded, report.End);
        foreach (var file in new[] { AnalysisFolder.WorldStateFile, AnalysisFolder.ResultFile, AnalysisFolder.HeatmapFile,
                     AnalysisFolder.CalibrationFile, AnalysisFolder.TableFile, AnalysisFolder.EngineFile,
                     AnalysisFolder.TrackerFile, AnalysisFolder.RulesFile })
            Assert.True(File.Exists(Path.Combine(_folder, file)), file);
        Assert.Equal(video, AnalysisFolder.Load(_folder).Video);

        var saved = FoosballResult.Load(Path.Combine(_folder, AnalysisFolder.ResultFile));
        var frames = WorldStateReplay.ReadObservations(Path.Combine(_folder, AnalysisFolder.WorldStateFile)).Count();
        Assert.Equal((report.Result.Score, 120.0, Stride), (saved.Score, saved.Fps, saved.Stride));
        Assert.Equal(report.Summary.Processed, frames);
        Assert.Equal(frames * Stride / 120.0, saved.DurationSeconds, 6);
    }

    [RequiresFfmpegFact]
    public void ARecordedMatchHasEveryCameraFrameAndOpensWithItsRecording()
    {
        var report = Play(new TableCamera(_detector, count: 600, jpeg: true), video: "played.avi", record: true);

        Assert.Equal(new RecordingReport(600, 0, 0, 0, null), report.Recording);
        var video = AnalysisFolder.Load(_folder).Video;
        Assert.Equal(Path.Combine(_folder, AnalysisFolder.RecordingFile), video);
        using var file = new VideoFileFrameSource(video);
        Assert.Equal((120.0, 600L), (file.Fps, file.FrameCount));
    }

    [RequiresFfmpegFact]
    public void AFailedRecordingLeavesAMatchWithoutSession()
    {
        var report = Play(new TableCamera(_detector), goalsToWin: 2, record: true); // no JPEGs to record

        Assert.NotNull(report.Recording!.Error);
        Assert.Equal((MatchEnd.GoalsReached, new Score(2, 0)), (report.End, report.Result.Score));
        Assert.True(File.Exists(Path.Combine(_folder, AnalysisFolder.ResultFile)));
        Assert.False(File.Exists(Path.Combine(_folder, AnalysisFolder.SessionFile)));
    }

    [Fact]
    public void WithoutARecordingThereIsNoSession()
    {
        Play(new TableCamera(_detector, count: 100));

        Assert.False(File.Exists(Path.Combine(_folder, AnalysisFolder.SessionFile)));
    }

    [Fact]
    public void ACameraFailureKeepsWhatWasSeenButNoResult()
    {
        Assert.Throws<IOException>(() => Play(new TableCamera(_detector, count: 100, failure: new IOException("unplugged"))));

        Assert.Equal(50, WorldStateReplay.ReadObservations(Path.Combine(_folder, AnalysisFolder.WorldStateFile)).Count());
        Assert.False(File.Exists(Path.Combine(_folder, AnalysisFolder.ResultFile)));
    }

    [Fact]
    public void TellsEachGoalWhileTheMatchRunsWithTheTimeOfItsFrame()
    {
        var told = new List<(Score Score, int Frames, bool HasTime)>();

        var report = Play(new TableCamera(_detector), goalsToWin: 2, onUpdate: (update, score, capturedAt) =>
        {
            if (update.Goals.Count > 0) told.Add((score, _detector.Detected, capturedAt is not null));
        });

        Assert.Equal([new Score(1, 0), new Score(2, 0)], told.Select(t => t.Score));
        Assert.All(told, t => Assert.True(t.HasTime));
        Assert.InRange(told[0].Frames, 30, report.Summary.Processed - 100); // the first one long before the end
    }

    [Fact]
    public void AMatchEndedBeforeItsFirstFrameIsSaved()
    {
        var report = Play(new TableCamera(_detector), stop: new CancellationToken(canceled: true));

        Assert.Equal((MatchEnd.Stopped, new Score(0, 0)), (report.End, report.Result.Score));
        Assert.Empty(FoosballResult.Load(Path.Combine(_folder, AnalysisFolder.ResultFile)).Shots);
    }

    [Fact]
    public void SavesTheNicksWithTheStatisticsAsTheyAreAtTheEnd()
    {
        var players = new MatchPlayers("Ala", null);
        _detector.OnFrame = n => { if (n == 100) players = new MatchPlayers("Ala", "Olek"); };

        Play(new TableCamera(_detector, count: 600), players: () => players);

        var saved = FoosballResult.Load(Path.Combine(_folder, AnalysisFolder.ResultFile)).Players;
        Assert.Equal(("Ala", "Olek"), (saved.Left.Nick, saved.Right.Nick));
        Assert.True(saved.Left.Goals > 0);
        Assert.Equal(new MatchPlayers("Ala", "Olek"), MatchPlayers.Load(_folder));
    }

    [Fact]
    public void AMatchTheCameraBrokeOffKeepsItsNicks()
    {
        var players = new MatchPlayers("Ala", "Olek");

        Assert.Throws<IOException>(() => Play(new TableCamera(_detector, count: 100, failure: new IOException("unplugged")), players: () => players));

        Assert.Equal(players, MatchPlayers.Load(_folder));
    }

    [Fact]
    public void NicksThatCannotBeSavedDoNotStopTheMatch()
    {
        Directory.CreateDirectory(Path.Combine(_folder, AnalysisFolder.PlayersFile)); // a folder in the file's place

        Play(new TableCamera(_detector, count: 600), players: () => new MatchPlayers("Ala", "Olek"));

        Assert.Equal("Ala", FoosballResult.Load(Path.Combine(_folder, AnalysisFolder.ResultFile)).Players.Left.Nick);
    }

    [RequiresFfmpegFact]
    public void EveryGoalHasItsClip()
    {
        Play(new TableCamera(_detector, jpeg: true), goalsToWin: 2, clips: true);

        var folder = Path.Combine(_folder, AnalysisFolder.ClipsFolder);
        var clips = GoalClip.LoadAll(folder);
        var goals = FoosballResult.Load(Path.Combine(_folder, AnalysisFolder.ResultFile)).Goals;
        Assert.Equal(2, goals.Count);
        Assert.Equal(goals.Select((g, i) => (i + 1, g.Seconds, g.Side, $"goal-0{i + 1}.mp4")), clips.Select(c => (c.Goal, c.Seconds, c.Side, c.File)));
        // The first one from the start of the match, the second one until its end, soon after the goal.
        Assert.Equal(0, clips[0].FromSeconds);
        Assert.Equal(goals[0].Seconds + 1, clips[0].ToSeconds, 0.01);
        Assert.Equal(goals[1].Seconds - 2, clips[1].FromSeconds, 0.01);
        Assert.InRange(clips[1].ToSeconds - goals[1].Seconds, 0.29, 1.001);
        foreach (var clip in clips)
        {
            using var video = new VideoFileFrameSource(Path.Combine(folder, clip.File));
            Assert.Equal(120, video.Fps, 3);
            Assert.InRange(video.FrameCount!.Value, (clip.ToSeconds - clip.FromSeconds) * 120, (clip.ToSeconds - clip.FromSeconds) * 120 + 2);
        }
    }

    [RequiresFfmpegFact]
    public void AClipCanBePlayedWhileTheMatchGoesOn()
    {
        var told = new List<GoalClip>();
        using var first = new ManualResetEventSlim();
        var during = false;
        // At 2.5 s, when the first clip is complete, the match waits for it.
        _detector.OnFrame = n => { if (n == 150) during = first.Wait(TimeSpan.FromSeconds(20)); };

        Play(new TableCamera(_detector, jpeg: true), goalsToWin: 2, clips: true, onClip: clip =>
        {
            Assert.True(File.Exists(Path.Combine(_folder, AnalysisFolder.ClipsFolder, clip.File)));
            told.Add(clip);
            first.Set();
            throw new InvalidOperationException("the TV's trouble, not the match's");
        });

        Assert.True(during);
        Assert.Equal(2, told.Count);
        Assert.Equal(told, GoalClip.LoadAll(Path.Combine(_folder, AnalysisFolder.ClipsFolder)));
    }

    [RequiresFfmpegFact]
    public void TheEndIsToldBeforeTheLastClipIsMade()
    {
        var told = new List<string>();

        Play(new TableCamera(_detector, jpeg: true), goalsToWin: 2, clips: true,
            onUpdate: (update, score, _) => { if (update.Goals.Count > 0) Tell($"{score.Left}:{score.Right}"); },
            onClip: clip => { if (clip.Goal == 2) Tell("last clip"); },
            onEnd: () => Tell(File.Exists(Path.Combine(_folder, AnalysisFolder.ResultFile)) ? "end, too late" : "end"));

        Assert.Equal(["1:0", "2:0", "end", "last clip"], told);

        void Tell(string what) { lock (told) told.Add(what); }
    }

    [Fact]
    public void ABrokenMatchHasNoEnd()
    {
        var ended = false;

        Assert.Throws<IOException>(() => Play(new TableCamera(_detector, count: 100, failure: new IOException("unplugged")), onEnd: () => ended = true));

        Assert.False(ended);
    }

    [RequiresFfmpegFact]
    public void AGoalBeforeTheCameraFailedKeepsItsClip()
    {
        Assert.Throws<IOException>(() => Play(new TableCamera(_detector, count: 300, failure: new IOException("unplugged"), jpeg: true), clips: true));

        Assert.Equal("goal-01.mp4", Assert.Single(GoalClip.LoadAll(Path.Combine(_folder, AnalysisFolder.ClipsFolder))).File);
    }

    [RequiresFfmpegFact]
    public void AMatchWhoseClipsFailIsSaved()
    {
        var report = Play(new TableCamera(_detector), goalsToWin: 2, clips: true); // no JPEGs to make them of

        Assert.Equal((MatchEnd.GoalsReached, new Score(2, 0)), (report.End, report.Result.Score));
        Assert.True(File.Exists(Path.Combine(_folder, AnalysisFolder.ResultFile)));
        Assert.False(Directory.Exists(Path.Combine(_folder, AnalysisFolder.ClipsFolder)));
    }

    private MatchReport Play(TableCamera camera, int goalsToWin = 10, double maxMinutes = 15, string? video = null,
        bool record = false, CancellationToken stop = default, Action<MatchUpdate, Score, TimeSpan?>? onUpdate = null,
        Func<MatchPlayers>? players = null, bool clips = false, Action<GoalClip>? onClip = null, Action? onEnd = null)
    {
        // Room for the few frames the camera may be ahead, so none is dropped however the threads run.
        var options = new LiveOptions(Stride, QueueLength: 100, goalsToWin, maxMinutes, _dir, record, RecordQueueLength: 1000,
            clips, ClipSecondsBefore: 2, ClipSecondsAfter: 1, ClipEncoder: "mpeg4", ClipBitrateKbps: 1000,
            Replay: true, ReplaySecondsBefore: 1, ReplaySecondsAfter: 0.5, ReplaySpeed: 0.25, _configs.Calibration,
            Url: "http://localhost:5000", EveningStartHour: 6, RankingSize: 5);
        return new LiveMatch(options, _configs, NullLogger.Instance).Play(camera, 1.5, _detector, _folder, video, stop, onUpdate, players, onClip, onEnd);
    }

    /// <summary>120 fps by its timestamps, but as fast as the detector takes the frames.</summary>
    private sealed class TableCamera(ScoringBall detector, int count = 3000, Exception? failure = null, bool jpeg = false) : IFrameSource
    {
        public double Fps => 120;
        public int Width => 800;
        public int Height => 600;
        public long? FrameCount => null;
        public bool Disposed { get; private set; }

        public IEnumerable<VideoFrame> ReadFrames()
        {
            using var picture = new Mat(64, 64, MatType.CV_8UC3, Scalar.All(90));
            Cv2.ImEncode(".jpg", picture, out var bytes);
            for (var i = 0; i < count; i++)
            {
                SpinWait.SpinUntil(() => i / Stride - detector.Detected < 4, TimeSpan.FromSeconds(1));
                yield return new VideoFrame(i, TimeSpan.FromSeconds(i / Fps), new Mat(1, 1, MatType.CV_8UC3),
                    Jpeg: jpeg ? Mat.FromPixelData(1, bytes.Length, MatType.CV_8UC1, bytes).Clone() : null);
            }
            if (failure is not null) throw failure;
        }

        public void Dispose() => Disposed = true;
    }

    /// <summary>In each 3 s: the ball rests, rolls behind the goal line at x = 700 px by 0.75 s, lies there and rolls back.</summary>
    private sealed class ScoringBall : IFoosballDetector
    {
        private int _detected;

        public int Detected => Volatile.Read(ref _detected);
        public Action<int>? OnFrame { get; set; }

        public FrameDetections Detect(Mat image)
        {
            var t = Detected * Stride / 120.0 % 3;
            var x = t switch
            {
                < 0.5 => 500,
                < 0.75 => 500 + 220 * (t - 0.5) / 0.25,
                < 1.5 => 720,
                < 2.5 => 720 - 220 * (t - 1.5),
                _ => 500,
            };
            var number = Interlocked.Increment(ref _detected);
            OnFrame?.Invoke(number);
            return new(new Detection(new Rect2f((float)x - 10, 265, 20, 20), 0.9f), []);
        }

        public void Dispose() { }
    }
}
