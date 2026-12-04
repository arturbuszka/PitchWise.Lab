using PitchWise.Engine;

namespace PitchWise.Foosball;

/// <summary>Possession of one player (side of the table) or one rod.</summary>
/// <param name="Seconds">Time the ball was theirs.</param>
/// <param name="Share">Of the time the ball was visible, so the players' shares plus loose and contested add up to 1.</param>
public sealed record PossessionShare(double Seconds, double Share);

/// <summary>Possession of one rod, named as in <c>table.json</c>.</summary>
public sealed record RodPossession(TableSide Owner, RodRole Role, double Seconds, double Share);

/// <summary>Where the time with a visible ball went.</summary>
/// <param name="BallVisibleSeconds">Ball measured or predicted by the engine's filter; lost time is not in any share.</param>
/// <param name="Loose">Visible, but no figure near enough to own it.</param>
/// <param name="Contested">Figures of both players about equally close.</param>
/// <param name="RodChanges">
/// Times the ball went to a different rod than its previous owner's, loose or contested time in between
/// not counting as an owner. Far more of these than a person would count means possession flickers.
/// </param>
/// <param name="SideChanges">Of those, the ones to the other player.</param>
public sealed record PossessionReport(
    double BallVisibleSeconds,
    PossessionShare Left,
    PossessionShare Right,
    PossessionShare Loose,
    PossessionShare Contested,
    IReadOnlyList<RodPossession> Rods,
    int RodChanges,
    int SideChanges);

/// <summary>
/// Sums the engine's possession over a match, per player and per rod. The engine owns the ball by
/// figure; the figure id says which rod that is (<see cref="FigureIdentity"/>).
/// </summary>
/// <remarks>
/// Counts frames rather than timestamp differences: every frame stands for one frame interval, so a
/// gap in the recording (frames missing, timestamps jumping) adds nothing instead of handing its whole
/// length to whoever owned the ball before it.
/// </remarks>
public sealed class PossessionStats(TableModel table)
{
    private readonly int[] _rodFrames = new int[table.Rods.Count];
    private int _visible, _loose, _contested, _rodChanges, _sideChanges;
    private int? _lastRod;

    public void Add(WorldState state)
    {
        if (state.Ball.Confidence <= 0) return;
        _visible++;

        if (state.Context.PossessingPlayerId is int owner)
        {
            var rod = FigureIdentity.RodOf(owner);
            _rodFrames[rod]++;
            if (_lastRod is int last && last != rod)
            {
                _rodChanges++;
                if (table.Rods[last].Owner != table.Rods[rod].Owner) _sideChanges++;
            }
            _lastRod = rod;
        }
        else if (state.Context.Possession == PossessionState.Contested)
            _contested++;
        else
            _loose++;
    }

    /// <param name="frameSeconds">Time one frame stands for: stride / fps of the recording.</param>
    public PossessionReport Report(double frameSeconds)
    {
        PossessionShare Share(int frames) => new(frames * frameSeconds, _visible > 0 ? (double)frames / _visible : 0);

        int SideFrames(TableSide side) => table.Rods.Select((rod, i) => rod.Owner == side ? _rodFrames[i] : 0).Sum();

        var rods = new List<RodPossession>();
        for (var i = 0; i < table.Rods.Count; i++)
        {
            var share = Share(_rodFrames[i]);
            rods.Add(new RodPossession(table.Rods[i].Owner, table.Rods[i].Role, share.Seconds, share.Share));
        }
        return new PossessionReport(_visible * frameSeconds, Share(SideFrames(TableSide.Left)), Share(SideFrames(TableSide.Right)),
            Share(_loose), Share(_contested), rods, _rodChanges, _sideChanges);
    }
}
