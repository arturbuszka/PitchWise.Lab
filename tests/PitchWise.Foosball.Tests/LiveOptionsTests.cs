using System.Text.Json;
using PitchWise.Foosball.Host;
using PitchWise.Foosball.Vision.Frames;

namespace PitchWise.Foosball.Tests;

public sealed class LiveOptionsTests : IDisposable
{
    private static readonly string Repo = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "live.json"));
    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void ReadsTheRepoConfig()
    {
        var options = Load(Repo);

        Assert.Equal((1, 1, 10, 15.0), (options.Stride, options.QueueLength, options.GoalsToWin, options.MaxMinutes));
        Assert.Equal((true, 120), (options.Record, options.RecordQueueLength));
        Assert.Equal((true, new ClipOptions(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1), "libopenh264", 8000)), (options.Clips, options.Clip));
        Assert.Equal((true, 1.0, 0.5, 0.25), (options.Replay, options.ReplaySecondsBefore, options.ReplaySecondsAfter, options.ReplaySpeed));
        Assert.Equal(("http://localhost:5000", 6, 5), (options.Url, options.EveningStartHour, options.RankingSize));
    }

    [Theory]
    [InlineData("\"stride\"", "\"strde\"")] // misspelt: unknown, and the real one missing
    [InlineData("\"goalsToWin\": 10,", "")]
    [InlineData("\"record\": true,", "")]
    [InlineData("\"stride\": 1,", "\"stride\": 1, \"extra\": 1,")]
    public void RejectsUnknownAndMissingKeys(string from, string to)
    {
        Assert.Contains(from, Repo);
        Assert.Throws<JsonException>(() => Load(Repo.Replace(from, to)));
    }

    [Theory]
    [InlineData("\"stride\": 1", "\"stride\": 0")]
    [InlineData("\"queueLength\": 1", "\"queueLength\": 0")]
    [InlineData("\"recordQueueLength\": 120", "\"recordQueueLength\": 0")]
    [InlineData("\"goalsToWin\": 10", "\"goalsToWin\": -1")]
    [InlineData("\"maxMinutes\": 15", "\"maxMinutes\": 0")]
    [InlineData("\"clipSecondsBefore\": 2", "\"clipSecondsBefore\": -1")]
    [InlineData("\"clipSecondsAfter\": 1", "\"clipSecondsAfter\": 600")]
    [InlineData("\"libopenh264\"", "\"\"")]
    [InlineData("\"clipBitrateKbps\": 8000", "\"clipBitrateKbps\": 0")]
    [InlineData("\"replaySecondsBefore\": 1", "\"replaySecondsBefore\": -1")]
    [InlineData("\"replaySecondsAfter\": 0.5", "\"replaySecondsAfter\": -1")]
    [InlineData("\"replaySpeed\": 0.25", "\"replaySpeed\": 0")]
    [InlineData("\"replaySpeed\": 0.25", "\"replaySpeed\": 2")]
    [InlineData("\"data/matches\"", "\"\"")]
    [InlineData("\"http://localhost:5000\"", "\"localhost:5000\"")]
    [InlineData("\"eveningStartHour\": 6", "\"eveningStartHour\": 24")]
    [InlineData("\"rankingSize\": 5", "\"rankingSize\": 0")]
    public void RejectsValuesThatMakeNoMatch(string from, string to)
    {
        Assert.Contains(from, Repo);
        Assert.Throws<InvalidDataException>(() => Load(Repo.Replace(from, to)));
    }

    private LiveOptions Load(string json)
    {
        File.WriteAllText(_path, json);
        return LiveOptions.Load(_path);
    }
}
