using PitchWise.Engine;

namespace PitchWise.Foosball;

/// <summary>
/// Figures enter the engine as players, one each, because the ball is controlled by a particular
/// figure, not by a rod. The id still names the rod, so per-rod statistics can group by it.
/// </summary>
public static class FigureIdentity
{
    private const int FiguresPerRodSlot = 10;

    /// <summary>Stable id of a figure: rod index × 10 + figure index, both 0-based.</summary>
    public static int Id(int rodIndex, int figureIndex)
    {
        if (figureIndex is < 0 or >= FiguresPerRodSlot)
            throw new ArgumentOutOfRangeException(nameof(figureIndex), figureIndex, "A rod holds at most 10 figures");
        ArgumentOutOfRangeException.ThrowIfNegative(rodIndex);
        return rodIndex * FiguresPerRodSlot + figureIndex;
    }

    /// <summary>Index into <see cref="TableModel.Rods"/>.</summary>
    public static int RodOf(int id) => id / FiguresPerRodSlot;

    public static int FigureOf(int id) => id % FiguresPerRodSlot;

    /// <summary>The engine knows teams, the table knows sides: Left is team A.</summary>
    public static TeamId TeamOf(TableSide side) => side == TableSide.Left ? TeamId.A : TeamId.B;

    public static PlayerRole RoleOf(RodRole role) => role == RodRole.Goalkeeper ? PlayerRole.Goalkeeper : PlayerRole.Player;
}
