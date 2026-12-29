using Microsoft.Extensions.Logging.Abstractions;
using PitchWise.Foosball.Host;

namespace PitchWise.Foosball.Tests;

public sealed class TablePlayersTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("foosball-table-").FullName;
    private readonly MatchBoard _board = new(rankingSize: 5);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ChangesReachTheBoard()
    {
        var table = Open();

        Assert.True(table.Seat(TableSide.Left, " Ala "));
        Assert.True(table.Seat(TableSide.Right, "Olek"));
        AssertPlayers(table, "Ala", "Olek");
        Assert.Equal(["Olek", "Ala"], _board.Current.Nicks);

        table.Swap();
        AssertPlayers(table, "Olek", "Ala");

        Assert.True(table.Seat(TableSide.Left, null));
        AssertPlayers(table, null, "Ala");

        table.Clear();
        AssertPlayers(table, null, null);
        Assert.Equal(["Olek", "Ala"], _board.Current.Nicks);
    }

    [Fact]
    public void NobodyPlaysAgainstThemselves()
    {
        var table = Open();
        table.Seat(TableSide.Left, "Ala");
        table.Seat(TableSide.Right, "Olek");

        table.Seat(TableSide.Right, "ala");

        AssertPlayers(table, null, "Ala"); // moved over, in the spelling known first
        Assert.Equal(["Ala", "Olek"], _board.Current.Nicks);
    }

    [Fact]
    public void ARefusedNickChangesNothing()
    {
        var table = Open();
        table.Seat(TableSide.Left, "Ala");
        var before = _board.Current;

        Assert.False(table.Seat(TableSide.Left, "<script>"));
        Assert.False(table.Seat(TableSide.Left, ""));
        Assert.False(table.Seat((TableSide)7, "Olek"));

        Assert.Equal(before, _board.Current);
    }

    [Fact]
    public void AfterARestartTheNicksAreKnownAndTheTableIsFree()
    {
        var table = Open();
        table.Seat(TableSide.Left, "Żółw");
        table.Seat(TableSide.Right, "Ala");
        table.Seat(TableSide.Left, "Żółw"); // again: now the latest

        Assert.Contains("Żółw", File.ReadAllText(Path.Combine(_dir, "matches", TablePlayers.FileName)));
        AssertPlayers(Open(), null, null);
        Assert.Equal(["Żółw", "Ala"], _board.Current.Nicks);
    }

    [Fact]
    public void TheListLosesWhoWasNotHereTheLongest()
    {
        var table = Open();
        for (var i = 0; i <= TablePlayers.MaxNicks; i++) table.Seat(TableSide.Left, $"p{i}");

        Assert.Equal(TablePlayers.MaxNicks, _board.Current.Nicks.Count);
        Assert.Equal($"p{TablePlayers.MaxNicks}", _board.Current.Nicks[0]);
        Assert.DoesNotContain("p0", _board.Current.Nicks);
    }

    [Fact]
    public void AListEditedByHandIsCheckedToo()
    {
        Write("""["Ala", "ala", null, "<b>x</b>", " Olek ",]""");

        Open();

        Assert.Equal(["Ala", "Olek"], _board.Current.Nicks);
    }

    [Fact]
    public void ABrokenListIsSetAside()
    {
        Write("""["Ala", """);

        Open().Seat(TableSide.Left, "Olek");

        Assert.Equal(["Olek"], _board.Current.Nicks);
        Assert.Equal("""["Ala", """, File.ReadAllText(Path.Combine(_dir, "matches", TablePlayers.FileName + ".bad")));
    }

    [Fact]
    public void WhenTheListCannotBeSavedThePlayersStillChange()
    {
        File.WriteAllText(Path.Combine(_dir, "matches"), ""); // a file in the folder's place

        var table = Open();

        Assert.True(table.Seat(TableSide.Left, "Ala"));
        AssertPlayers(table, "Ala", null);
    }

    private TablePlayers Open() => new(Path.Combine(_dir, "matches"), _board, NullLogger<TablePlayers>.Instance);

    private void Write(string json)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "matches"));
        File.WriteAllText(Path.Combine(_dir, "matches", TablePlayers.FileName), json);
    }

    private void AssertPlayers(TablePlayers table, string? left, string? right)
    {
        Assert.Equal(new MatchPlayers(left, right), table.Current);
        Assert.Equal(table.Current, _board.Current.Players);
    }
}
