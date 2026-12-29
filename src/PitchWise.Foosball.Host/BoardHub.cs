using Microsoft.AspNetCore.SignalR;

namespace PitchWise.Foosball.Host;

/// <summary>The pages' connection: they get every <see cref="BoardState"/> as <c>state</c> and send the button presses and the players.</summary>
public sealed class BoardHub(MatchBoard board, MatchControl control, TablePlayers players) : Hub
{
    public const string Path = "/board";
    public const string StateMessage = "state";

    /// <summary>The current state at once, so a refreshed page does not wait for the next goal.</summary>
    public override Task OnConnectedAsync() => Clients.Caller.SendAsync(StateMessage, board.Current, Context.ConnectionAborted);

    public bool Start() => control.Start();

    public bool End() => control.End();

    public bool Seat(TableSide side, string? nick) => players.Seat(side, nick);

    public void Swap() => players.Swap();

    public void Clear() => players.Clear();
}

/// <summary>Sends each change of the <see cref="MatchBoard"/> to the pages, on its own task, so a slow or broken page never holds up the match.</summary>
public sealed class BoardSender(MatchBoard board, IHubContext<BoardHub> hub, ILogger<BoardSender> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var state in board.Changes.ReadAllAsync(stoppingToken))
        {
            try
            {
                await hub.Clients.All.SendAsync(BoardHub.StateMessage, state, stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                // An exception that leaves a BackgroundService would end the program, and the match with it.
                logger.LogWarning(e, "The pages did not get a change");
            }
        }
    }
}
