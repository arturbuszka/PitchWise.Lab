using PitchWise.Foosball.Host;

namespace PitchWise.Foosball.Tests;

public sealed class MatchBoardTests
{
    private static readonly DateTime Started = new(2026, 12, 29, 20, 0, 0);
    private readonly MatchBoard _board = new(rankingSize: 2);

    [Fact]
    public void AMatchStartsFromZeroAndItsScoreStaysAfterwards()
    {
        _board.Playing(Started, EveningRanking.Empty);
        Assert.Equal((BoardPhase.Playing, new Score(0, 0)), (_board.Current.Phase, _board.Current.Score));

        _board.Add(Shots(5), new Score(1, 0), frameAt: 123);
        Assert.Equal((new Score(1, 0), 123.0), (_board.Current.Score, _board.Current.FrameAt));

        _board.Waiting(new EveningRanking(1, [], []));
        Assert.Equal((BoardPhase.Waiting, new Score(1, 0), 1), (_board.Current.Phase, _board.Current.Score, _board.Current.Evening.Matches));
        Assert.Null(_board.Current.FrameAt); // not the frame's doing

        _board.Playing(Started, EveningRanking.Empty);
        Assert.Equal((new Score(0, 0), null, null), (_board.Current.Score, _board.Current.LastShot, _board.Current.FastestShot));
    }

    [Fact]
    public void ShotsEnterTheRankingAtOnce()
    {
        _board.Playing(Started, new EveningRanking(3, [new(TableSide.Right, 20, Started.AddHours(-1)), new(TableSide.Left, 4, Started.AddHours(-1))], []));

        _board.Add(Shots(12), new Score(0, 0), null);
        _board.Add(Shots(7), new Score(0, 0), null);
        _board.Add(new MatchUpdate([], []), new Score(0, 1), null); // a goal long after its shot

        var state = _board.Current;
        Assert.Equal((7.0, 12.0), (state.LastShot!.Kmh, state.FastestShot!.Kmh));
        Assert.Equal([20, 12], state.Evening.Fastest.Select(s => s.Kmh));
        Assert.Equal(Started.AddSeconds(30), state.Evening.Fastest[1].At);
    }

    [Fact]
    public void AFailedMatchTakesItsShotsWithIt()
    {
        _board.Playing(Started, EveningRanking.Empty);
        _board.Add(Shots(12), new Score(1, 0), null);

        _board.Failed("unplugged", EveningRanking.Empty);
        Assert.Equal((BoardPhase.Failed, "unplugged"), (_board.Current.Phase, _board.Current.Error));
        Assert.Empty(_board.Current.Evening.Fastest);

        _board.Starting();
        Assert.Null(_board.Current.Error);
    }

    [Fact]
    public void ALastScoreIsNotCreditedToNewPlayers()
    {
        _board.Seated(new("Ala", null), ["Ala"]);
        _board.Playing(Started, EveningRanking.Empty);
        _board.Add(Shots(5), new Score(1, 0), null);

        _board.Seated(new("Ala", "Olek"), ["Olek", "Ala"]); // forgotten before the match
        Assert.Equal((new Score(1, 0), new MatchPlayers("Ala", "Olek")), (_board.Current.Score, _board.Current.Players));

        _board.Waiting(EveningRanking.Empty);
        _board.Seated(new("Ala", "Olek"), ["Ola", "Olek", "Ala"]);
        Assert.Equal(new Score(1, 0), _board.Current.Score); // the same players

        _board.Seated(new("Ola", "Olek"), ["Ola", "Olek", "Ala"]);
        Assert.Equal((null, null, null), (_board.Current.Score, _board.Current.LastShot, _board.Current.FastestShot));
    }

    [Fact]
    public void ANickChosenDuringTheMatchGoesToItsShotsOnly()
    {
        _board.Playing(Started, new EveningRanking(1, [new(TableSide.Left, 20, Started.AddHours(-1), "Ola")], []));
        _board.Add(Shots(12), new Score(0, 0), null);
        Assert.Null(_board.Current.LastShot!.Nick);

        _board.Seated(new("Ala", "Olek"), ["Olek", "Ala", "Ola"]);
        Assert.Equal(["Ola", "Ala"], _board.Current.Evening.Fastest.Select(s => s.Nick));
        Assert.Equal(("Ala", "Ala"), (_board.Current.LastShot!.Nick, _board.Current.FastestShot!.Nick));

        _board.Add(Shots(7), new Score(0, 0), null);
        Assert.Equal((7.0, "Ala"), (_board.Current.LastShot!.Kmh, _board.Current.LastShot.Nick));
    }

    [Fact]
    public void AReplayStaysAfterTheMatchUntilTheNextOne()
    {
        _board.Playing(Started, EveningRanking.Empty);
        _board.Replay(ReplayOf(1));
        _board.Add(Shots(5), new Score(2, 0), null);
        Assert.Equal(ReplayOf(1), _board.Current.Replay); // the second goal has no clip yet
        _board.Replay(ReplayOf(2));
        _board.Waiting(EveningRanking.Empty);
        Assert.Equal(ReplayOf(2), _board.Current.Replay);

        _board.Starting();
        Assert.Null(_board.Current.Replay);
    }

    [Fact]
    public void ABrokenMatchAndNewPlayersTakeTheReplayAway()
    {
        _board.Playing(Started, EveningRanking.Empty);
        _board.Replay(ReplayOf(1));
        _board.Seated(new("Ala", "Olek"), ["Olek", "Ala"]); // a correction
        Assert.NotNull(_board.Current.Replay);
        _board.Waiting(EveningRanking.Empty);
        _board.Seated(new("Ola", "Olek"), ["Ola", "Olek", "Ala"]);
        Assert.Null(_board.Current.Replay);

        _board.Playing(Started, EveningRanking.Empty);
        _board.Replay(ReplayOf(1));
        _board.Failed("unplugged", EveningRanking.Empty);
        Assert.Null(_board.Current.Replay);
    }

    [Fact]
    public void TheLastReplayComesWhileTheMatchIsSavedUnlessNewPlayersAreThere()
    {
        _board.Playing(Started, EveningRanking.Empty);
        _board.Add(Shots(5), new Score(1, 0), null);
        _board.Saving();
        Assert.Equal((BoardPhase.Saving, new Score(1, 0)), (_board.Current.Phase, _board.Current.Score));
        _board.Replay(ReplayOf(1));
        Assert.Equal(ReplayOf(1), _board.Current.Replay);

        _board.Playing(Started, EveningRanking.Empty);
        _board.Saving();
        _board.Seated(new("Ala", "Olek"), ["Olek", "Ala"]);
        _board.Replay(ReplayOf(1));
        Assert.Equal((null, null), (_board.Current.Score, _board.Current.Replay));
    }

    private static GoalReplay ReplayOf(int goal) => new($"clips/2026-12-29_20-00-00/{goal}", 3, 4.5, 0.25, TableSide.Left);

    [Fact]
    public void ASlowReaderGetsOnlyTheNewestStateAndHoldsNothingUp()
    {
        _board.Playing(Started, EveningRanking.Empty);
        for (var i = 1; i <= 1000; i++) _board.Add(Shots(i), new Score(i, 0), null); // nobody reads

        Assert.True(_board.Changes.TryRead(out var state));
        Assert.Equal(_board.Current, state);
        Assert.Equal(new Score(1000, 0), state.Score);
        Assert.False(_board.Changes.TryRead(out _));
    }

    private static MatchUpdate Shots(params double[] kmh) =>
        new([.. kmh.Select(k => new ShotEntry(30, 30.1, k, TableSide.Left, RodRole.Attack, 0, ShotOutcome.Wide))], []);
}
