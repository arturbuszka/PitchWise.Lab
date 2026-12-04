using System.Text.Json.Serialization;
using PitchWise.Engine;

namespace PitchWise.Foosball;

/// <summary>The grid of the ball heatmap, read from the <c>heatmap</c> section of <c>rules.json</c>.</summary>
/// <param name="CellSize">Side of one square cell, in metres.</param>
/// <param name="PixelsPerMetre">Scale of <c>heatmap.png</c>.</param>
public sealed record HeatmapOptions([property: JsonRequired] double CellSize, [property: JsonRequired] double PixelsPerMetre)
{
    public static HeatmapOptions Load(string path)
    {
        var options = RulesFile.Load(path).Heatmap;
        if (options.CellSize <= 0 || options.PixelsPerMetre <= 0)
            throw new InvalidDataException($"{path}: heatmap cellSize and pixelsPerMetre must be positive");
        return options;
    }
}

/// <summary>Where the measured ball was on the field.</summary>
/// <param name="CellSize">Side of one cell, metres; the last column and row may stick out past the field.</param>
/// <param name="Seconds">Time per cell: <c>Seconds[row][column]</c>, row 0 at y = 0, column 0 at x = 0 (the Left goal).</param>
/// <param name="MeasuredSeconds">All the time in the map: the sum of <paramref name="Seconds"/>.</param>
/// <param name="LeftHalf">Share of <paramref name="MeasuredSeconds"/> on the Left player's half (x below half the length).</param>
public sealed record HeatmapReport(double CellSize, int Columns, int Rows, double[][] Seconds, double MeasuredSeconds,
    double LeftHalf, double RightHalf);

/// <summary>
/// Sums where the ball was over a match. Only measured positions on the field count: a predicted ball is a
/// guess, and one in the goal's pocket after a goal is not play.
/// </summary>
/// <remarks>Counts frames, as <see cref="PossessionStats"/> does, so a gap in the recording adds nothing.</remarks>
public sealed class BallHeatmap(HeatmapOptions options, TableModel table)
{
    private readonly int _columns = Cells(table.Length, options.CellSize);
    private readonly int _rows = Cells(table.Width, options.CellSize);
    private readonly Dictionary<(int Row, int Column), int> _frames = [];
    private int _total, _left;

    public void Add(WorldState state)
    {
        var ball = state.Ball;
        if (ball.Confidence <= 0 || ball.Interpolated) return;
        if (ball.X < 0 || ball.X > table.Length || ball.Y < 0 || ball.Y > table.Width) return;

        // A ball exactly on the far edge belongs to the last cell.
        var cell = (Math.Min((int)(ball.Y / options.CellSize), _rows - 1), Math.Min((int)(ball.X / options.CellSize), _columns - 1));
        _frames[cell] = _frames.GetValueOrDefault(cell) + 1;
        _total++;
        if (ball.X < table.Length / 2) _left++;
    }

    /// <summary>Cells to cover <paramref name="length"/>; a length of whole cells (0.585 / 0.015) gets no extra empty one from rounding.</summary>
    private static int Cells(double length, double cell) => Math.Max(1, (int)Math.Ceiling(length / cell - 1e-9));

    /// <param name="frameSeconds">Time one frame stands for: stride / fps of the recording.</param>
    public HeatmapReport Report(double frameSeconds)
    {
        var seconds = new double[_rows][];
        for (var r = 0; r < _rows; r++)
        {
            seconds[r] = new double[_columns];
            for (var c = 0; c < _columns; c++) seconds[r][c] = _frames.GetValueOrDefault((r, c)) * frameSeconds;
        }
        var left = _total > 0 ? (double)_left / _total : 0;
        return new HeatmapReport(options.CellSize, _columns, _rows, seconds, _total * frameSeconds,
            left, _total > 0 ? 1 - left : 0);
    }
}
