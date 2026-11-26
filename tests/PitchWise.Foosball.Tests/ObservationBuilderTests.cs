using PitchWise.Engine;
using PitchWise.Engine.Rules;
using PitchWise.Foosball.Vision.Tracking;

namespace PitchWise.Foosball.Tests;

public class ObservationBuilderTests
{
    private static readonly TableModel Table = TableModel.Load(Path.Combine(AppContext.BaseDirectory, "table.json"));
    private static readonly EngineConfig Engine = FoosballEngineConfig.Load(Path.Combine(AppContext.BaseDirectory, "engine.json"), Table);

    [Fact]
    public void EveryFigureOfAKnownRodIsAPlayer()
    {
        var obs = Build(0, 0.0125, ball: Ball(0.3, 0.1), unknownRod: null);

        Assert.Equal(Table.Rods.Sum(r => r.FigureCount), obs.Players.Count);
        Assert.Equal(0.0125, obs.TimestampSeconds);
        Assert.False(obs.NormalizedCoords);
        Assert.Equal(0.3, obs.Ball.X);

        var keeper = obs.Players.Single(p => p.PlayerId == FigureIdentity.Id(5, 2));
        Assert.Equal(Table.Rods[5].X, keeper.X);
        Assert.Equal(Table.Width / 2 + 0.0915 + 0.01, keeper.Y, 1e-9);
        Assert.Equal(PlayerRole.Goalkeeper, keeper.Role);
        Assert.Equal(TeamId.B, keeper.Team); // rod 5 is the Right goalkeeper
        Assert.Equal(5, FigureIdentity.RodOf(keeper.PlayerId));
        Assert.Equal(2, FigureIdentity.FigureOf(keeper.PlayerId));
    }

    [Fact]
    public void UnknownRodHasNoPlayers()
    {
        var obs = Build(0, 0, Ball(0.3, 0.1), unknownRod: 2);

        Assert.DoesNotContain(obs.Players, p => FigureIdentity.RodOf(p.PlayerId) == 2);
        Assert.Equal(Table.Rods.Sum(r => r.FigureCount) - Table.Rods[2].FigureCount, obs.Players.Count);
    }

    [Fact]
    public void DumpReplaysWithFullPrecision()
    {
        var path = Path.GetTempFileName();
        try
        {
            var frames = Enumerable.Range(0, 48)
                .Select(i => Build(i, i / 239.493, Ball(0.1 + i * 0.0041234, 0.17), unknownRod: null)).ToList();
            using (var dump = WorldStateJsonl.TryCreate(path, new WorldStateJsonl.Header(239.493, 1, Table.Length, Table.Width, false))!)
                frames.ForEach(dump.Append);

            var read = WorldStateReplay.ReadObservations(path).ToList();
            Assert.Equal(frames.Count, read.Count);
            Assert.Equal(frames[7].TimestampSeconds, read[7].TimestampSeconds, 1e-6);
            Assert.Equal(frames[7].Ball.X, read[7].Ball.X, 1e-6);
            Assert.Equal(frames[7].Players.Count, read[7].Players.Count);

            var replay = WorldStateReplay.Run(path, [new PossessionRule()], Engine);
            Assert.Equal(frames.Count, replay.FramesReplayed);
            Assert.Equal(Table.Length, replay.Header.PitchLength);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static BallTrack Ball(double x, double y) =>
        new(new BallObservation(x, y, 0.9, true), new BallState(x, y, 0, 0, 0, false, 0.9));

    private static FrameObservation Build(int frame, double seconds, BallTrack ball, int? unknownRod)
    {
        var rods = Table.Rods.Select((rod, i) => new RodState(rod, 0.01,
            Enumerable.Range(0, rod.FigureCount).Select(f => Table.Width / 2 + (f - 1) * rod.FigureSpacing + 0.01).ToList(),
            Measured: i != unknownRod, Confidence: i == unknownRod ? 0 : 0.8)).ToList();
        return ObservationBuilder.Build(frame, TimeSpan.FromSeconds(seconds), ball, rods);
    }
}
