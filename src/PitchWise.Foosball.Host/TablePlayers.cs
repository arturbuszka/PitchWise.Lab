using System.Text.Encodings.Web;
using System.Text.Json;

namespace PitchWise.Foosball.Host;

/// <summary>
/// Who stands at the table, and the nicks known so far. The players stay for the next match until someone changes them;
/// a change during a match corrects that match. The pages change it; the match only reads <see cref="Current"/>, which
/// never waits for them or for the disk.
/// </summary>
public sealed class TablePlayers
{
    /// <summary>In the matches folder, so trying things out with a recording has a list of its own.</summary>
    public const string FileName = "nicks.json";

    /// <summary>The whole list goes to the pages with every change of the board, so it must not grow for ever.</summary>
    public const int MaxNicks = 200;

    // Relaxed: Polish letters stay readable for someone who edits the file. It never becomes part of a page.
    // A comma may stay behind when the last nick is deleted by hand.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        AllowTrailingCommas = true,
    };

    private readonly object _lock = new(); // one change at a time, so the board and the file get them in order
    private readonly string _path;
    private readonly MatchBoard _board;
    private readonly ILogger _logger;
    private volatile MatchPlayers _current = MatchPlayers.None;
    private IReadOnlyList<string> _nicks;

    public TablePlayers(string directory, MatchBoard board, ILogger<TablePlayers> logger)
    {
        (_path, _board, _logger) = (Path.Combine(directory, FileName), board, logger);
        _nicks = Load();
        _board.Seated(_current, _nicks);
    }

    public MatchPlayers Current => _current;

    /// <summary>Puts a player on a side and, when new, on the list. Someone already on the other side moves over.</summary>
    /// <param name="nick">As typed; null leaves the side without a player.</param>
    /// <returns>False when the nick is not allowed, see <see cref="Nick"/>; nothing changes then.</returns>
    public bool Seat(TableSide side, string? nick)
    {
        if (!Enum.IsDefined(side)) return false; // a page can send any number
        string? player = null;
        if (nick is not null && (player = Nick.Clean(nick)) is null) return false;
        lock (_lock)
        {
            // The spelling already known wins, or ala would get statistics apart from Ala.
            player = _nicks.FirstOrDefault(known => Nick.Comparer.Equals(known, player)) ?? player;
            var other = side == TableSide.Left ? _current.Right : _current.Left;
            if (player == other) other = null;
            var players = side == TableSide.Left ? new MatchPlayers(player, other) : new MatchPlayers(other, player);
            // The latest first: those who play tonight are at hand, and the list loses who was not here the longest.
            Change(players, player is null ? _nicks : [player, .. _nicks.Where(known => known != player).Take(MaxNicks - 1)]);
        }
        return true;
    }

    public void Swap()
    {
        lock (_lock) Change(new MatchPlayers(_current.Right, _current.Left), _nicks);
    }

    public void Clear()
    {
        lock (_lock) Change(MatchPlayers.None, _nicks);
    }

    private void Change(MatchPlayers players, IReadOnlyList<string> nicks)
    {
        var listChanged = !nicks.SequenceEqual(_nicks);
        if (players == _current && !listChanged) return;
        (_current, _nicks) = (players, nicks);
        _board.Seated(players, nicks);
        if (listChanged) Save();
    }

    private List<string> Load()
    {
        if (!File.Exists(_path)) return [];
        try
        {
            var saved = JsonSerializer.Deserialize<List<string?>>(File.ReadAllText(_path), JsonOptions) ?? [];
            return [.. saved.Select(Nick.Clean).OfType<string>().Distinct(Nick.Comparer).Take(MaxNicks)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning("The known nicks are lost, {Path} cannot be read: {Error}", _path, e.Message);
            SetAside();
            return [];
        }
    }

    /// <summary>Someone may still repair the file by hand, so the next save must not overwrite it.</summary>
    private void SetAside()
    {
        try
        {
            File.Move(_path, _path + ".bad", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("{Path} stays where it is: {Error}", _path, e.Message);
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            // Through a second file, so a power cut leaves the old list or the new one, never half of it.
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_nicks, JsonOptions));
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The known nicks were not saved: {Error}", e.Message);
        }
    }
}
