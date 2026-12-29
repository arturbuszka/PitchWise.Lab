namespace PitchWise.Foosball.Host;

/// <summary>
/// The start and end buttons: passes them from the page to <see cref="MatchService"/>. A press that makes no sense at
/// the moment, such as a second start, does nothing, so it cannot start the next match later by itself.
/// </summary>
public sealed class MatchControl
{
    private readonly object _lock = new();
    private TaskCompletionSource? _waiting;
    private CancellationTokenSource? _match;

    /// <returns>False when no match can start now.</returns>
    public bool Start()
    {
        lock (_lock) return _waiting?.TrySetResult() ?? false;
    }

    /// <summary>Ends the match being played; it is still saved.</summary>
    /// <returns>False when there is none.</returns>
    public bool End()
    {
        CancellationTokenSource? match;
        lock (_lock) match = _match;
        if (match is null) return false;
        try
        {
            match.Cancel();
            return true;
        }
        catch (ObjectDisposedException) // it ended by itself just now
        {
            return false;
        }
    }

    /// <summary>Until <see cref="Start"/> is called; earlier calls do not count.</summary>
    /// <exception cref="OperationCanceledException">The program is ending.</exception>
    public async Task WaitForStart(CancellationToken stop)
    {
        // Asynchronous continuations: the match must not run inside the page's Start call.
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock) _waiting = waiting;
        try
        {
            await waiting.Task.WaitAsync(stop);
        }
        finally
        {
            lock (_lock) _waiting = null;
        }
    }

    /// <summary>Plays a match that <see cref="End"/>, or <paramref name="stop"/>, can end through the token it is given.</summary>
    public void Run(Action<CancellationToken> play, CancellationToken stop)
    {
        using var match = CancellationTokenSource.CreateLinkedTokenSource(stop);
        lock (_lock) _match = match;
        try
        {
            play(match.Token);
        }
        finally
        {
            lock (_lock) _match = null;
        }
    }
}
