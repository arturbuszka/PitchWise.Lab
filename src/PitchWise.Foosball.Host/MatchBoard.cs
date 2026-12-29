using System.Threading.Channels;

namespace PitchWise.Foosball.Host;

/// <summary>
/// <c>Starting</c>: loading the detector or opening the camera. <c>Saving</c>: the match is over and its score final, but its files
/// are not finished, so the next one cannot start yet. <c>Failed</c>: as <c>Waiting</c>, but the last match broke off.
/// </summary>
public enum BoardPhase { Starting, Waiting, Playing, Saving, Failed }

/// <summary>Everything the pages show. Always the whole state, so a page that reconnects needs only the newest one.</summary>
/// <param name="Version">Grows with every change, so a page can tell an older state that arrives late.</param>
/// <param name="Score">Of the match being played or, between matches, of the last one; null before the first.</param>
/// <param name="LastShot">Null before the first shot of the match.</param>
/// <param name="FastestShot">Of this match.</param>
/// <param name="Error">Why the last match broke off.</param>
/// <param name="FrameAt">When the camera caught the frame behind the last shot or goal, in Unix milliseconds, to measure the
/// delay up to the screen; null when the state changed for another reason.</param>
/// <param name="Players">Who plays now or, between matches, next. <paramref name="Score"/> is always theirs.</param>
/// <param name="Nicks">All known ones, to choose from, the latest first.</param>
/// <param name="Replay">Of the latest goal with a clip; null when there is none or it is no longer to be shown. It stays after it was
/// played: a page plays it when it appears, not when it is there already on connecting.</param>
public sealed record BoardState(long Version, BoardPhase Phase, Score? Score, RankedShot? LastShot, RankedShot? FastestShot,
    string? Error, EveningRanking Evening, double? FrameAt,
    MatchPlayers Players, IReadOnlyList<string> Nicks, GoalReplay? Replay);

/// <summary>
/// What the TV shows now. The match writes it and never waits for a page: a change only replaces the state in memory,
/// and <see cref="BoardSender"/> sends it on from its own task.
/// </summary>
public sealed class MatchBoard(int rankingSize)
{
    private readonly object _lock = new();
    // One place: a sender that is behind skips to the newest state, and writing never blocks.
    private readonly Channel<BoardState> _changes = Channel.CreateBounded<BoardState>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
    private BoardState _current = new(0, BoardPhase.Starting, null, null, null, null, EveningRanking.Empty, null,
        MatchPlayers.None, [], null);
    private DateTime _started;

    public BoardState Current
    {
        get { lock (_lock) return _current; }
    }

    /// <summary>The changes, for one reader; those it was too slow for are left out.</summary>
    public ChannelReader<BoardState> Changes => _changes.Reader;

    /// <summary>No match is on. The last one's score stays.</summary>
    public void Waiting(EveningRanking evening) =>
        Change(s => s with { Phase = BoardPhase.Waiting, Error = null, Evening = evening });

    /// <summary>A match was asked for, the camera is not running yet.</summary>
    public void Starting() => Change(s => s with { Phase = BoardPhase.Starting, Error = null, Replay = null });

    public void Playing(DateTime started, EveningRanking evening) => Change(s =>
    {
        _started = started;
        return s with { Phase = BoardPhase.Playing, Score = new Score(0, 0), LastShot = null, FastestShot = null, Evening = evening, Replay = null };
    });

    /// <summary>New shots and goals of the match being played. Its shots enter the ranking at once.</summary>
    public void Add(MatchUpdate update, Score score, double? frameAt) => Change(s =>
    {
        var shots = update.Shots.Select(shot => new RankedShot(shot.Side, shot.Kmh, _started.AddSeconds(shot.Seconds), s.Players.Of(shot.Side))).ToList();
        return s with
        {
            Score = score,
            LastShot = shots.LastOrDefault() ?? s.LastShot,
            FastestShot = shots.Append(s.FastestShot).MaxBy(shot => shot?.Kmh),
            Evening = s.Evening.With(shots, rankingSize),
            FrameAt = frameAt,
        };
    });

    /// <summary>The match is over. The evening's ranking gets it with <see cref="Waiting"/>, once it is saved.</summary>
    public void Saving() => Change(s => s with { Phase = BoardPhase.Saving });

    /// <summary>
    /// A goal's clip can be played; it takes the place of an earlier one. After the last goal, <see cref="Waiting"/> leaves it.
    /// Without a score new players were chosen while the match was being saved, and the goal is not theirs.
    /// </summary>
    public void Replay(GoalReplay replay) => Change(s => s.Score is null ? s : s with { Replay = replay });

    /// <summary>
    /// The players or the known nicks changed. During a match its score stays: the change corrects who plays it. Between
    /// matches the last score goes, or the TV would credit it to the new players.
    /// </summary>
    public void Seated(MatchPlayers players, IReadOnlyList<string> nicks) => Change(s =>
    {
        var seated = s with { Players = players, Nicks = nicks };
        if (players == s.Players) return seated;
        if (s.Phase != BoardPhase.Playing) return seated with { Score = null, LastShot = null, FastestShot = null, Replay = null };
        RankedShot Correct(RankedShot shot) => shot.At >= _started ? shot with { Nick = players.Of(shot.Side) } : shot;
        return seated with
        {
            LastShot = s.LastShot is null ? null : Correct(s.LastShot),
            FastestShot = s.FastestShot is null ? null : Correct(s.FastestShot),
            Evening = s.Evening with { Fastest = [.. s.Evening.Fastest.Select(Correct)] }, // those of earlier matches keep theirs
        };
    });

    /// <param name="evening">The saved matches only: shots of the broken one are gone, as they are after a restart.</param>
    public void Failed(string error, EveningRanking evening) =>
        Change(s => s with { Phase = BoardPhase.Failed, Error = error, Evening = evening, Replay = null });

    private void Change(Func<BoardState, BoardState> change)
    {
        lock (_lock)
        {
            _current = change(_current with { FrameAt = null }) with { Version = _current.Version + 1 };
            _changes.Writer.TryWrite(_current);
        }
    }
}
