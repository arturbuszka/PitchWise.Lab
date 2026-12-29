using PitchWise.Foosball.Host;

namespace PitchWise.Foosball.Tests;

public sealed class MatchControlTests
{
    private readonly MatchControl _control = new();

    [Fact]
    public async Task AStartCountsOnlyWhileWaiting()
    {
        Assert.False(_control.Start()); // nobody waits: must not start the next match later

        var waiting = _control.WaitForStart(CancellationToken.None);
        Assert.False(waiting.IsCompleted);
        Assert.True(_control.Start());
        Assert.False(_control.Start()); // a double press
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(_control.Start());
    }

    [Fact]
    public async Task TheProgramCanEndWhileWaiting()
    {
        using var stop = new CancellationTokenSource();
        var waiting = _control.WaitForStart(stop.Token);

        stop.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void EndsOnlyTheMatchBeingPlayed()
    {
        Assert.False(_control.End());

        _control.Run(match =>
        {
            Assert.False(match.IsCancellationRequested);
            Assert.True(_control.End());
            Assert.True(match.IsCancellationRequested);
        }, CancellationToken.None);

        Assert.False(_control.End());
        _control.Run(match => Assert.False(match.IsCancellationRequested), CancellationToken.None); // the next one is not ended by it
    }

    [Fact]
    public void AFailedMatchCannotBeEndedAnyMore()
    {
        Assert.Throws<IOException>(() => _control.Run(_ => throw new IOException("unplugged"), CancellationToken.None));

        Assert.False(_control.End());
    }
}
