using System.Text.Json;
using PitchWise.Foosball.Host;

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

        Assert.Equal((2, 1, 10, 15.0), (options.Stride, options.QueueLength, options.GoalsToWin, options.MaxMinutes));
        Assert.Equal((true, 120), (options.Record, options.RecordQueueLength));
    }

    [Theory]
    [InlineData("\"stride\"", "\"strde\"")] // misspelt: unknown, and the real one missing
    [InlineData("\"goalsToWin\": 10,", "")]
    [InlineData("\"record\": true,", "")]
    [InlineData("\"stride\": 2,", "\"stride\": 2, \"extra\": 1,")]
    public void RejectsUnknownAndMissingKeys(string from, string to)
    {
        Assert.Contains(from, Repo);
        Assert.Throws<JsonException>(() => Load(Repo.Replace(from, to)));
    }

    [Theory]
    [InlineData("\"stride\": 2", "\"stride\": 0")]
    [InlineData("\"queueLength\": 1", "\"queueLength\": 0")]
    [InlineData("\"recordQueueLength\": 120", "\"recordQueueLength\": 0")]
    [InlineData("\"goalsToWin\": 10", "\"goalsToWin\": -1")]
    [InlineData("\"maxMinutes\": 15", "\"maxMinutes\": 0")]
    [InlineData("\"data/matches\"", "\"\"")]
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
