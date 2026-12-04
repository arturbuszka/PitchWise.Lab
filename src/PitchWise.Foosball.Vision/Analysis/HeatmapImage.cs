using OpenCvSharp;

namespace PitchWise.Foosball.Vision.Analysis;

/// <summary>
/// Draws a <see cref="HeatmapReport"/> as the field from above: x to the right from the Left goal, y down (image
/// rows). Rods and goals are in their player's colour (Left yellow, Right red).
/// </summary>
public static class HeatmapImage
{
    private static readonly Scalar EmptyColor = new(48, 48, 48);
    private static readonly Scalar LineColor = new(220, 220, 220);
    private static readonly Scalar LeftColor = new(0, 220, 255);  // yellow
    private static readonly Scalar RightColor = new(0, 0, 220);   // red

    public static Mat Render(HeatmapReport report, TableModel table, HeatmapOptions options)
    {
        var ppm = options.PixelsPerMetre;
        int Px(double metres) => (int)Math.Round(metres * ppm);

        var image = new Mat(Px(table.Width), Px(table.Length), MatType.CV_8UC3, EmptyColor);
        var colours = CellColours(report);
        for (var r = 0; r < report.Rows; r++)
        for (var c = 0; c < report.Columns; c++)
        {
            if (colours[r][c] is not Scalar colour) continue;
            var cell = new Rect(Px(c * report.CellSize), Px(r * report.CellSize),
                Px((c + 1) * report.CellSize) - Px(c * report.CellSize), Px((r + 1) * report.CellSize) - Px(r * report.CellSize));
            Cv2.Rectangle(image, cell, colour, -1);
        }

        foreach (var rod in table.Rods)
            Cv2.Line(image, new Point(Px(rod.X), 0), new Point(Px(rod.X), image.Rows - 1), ColorOf(rod.Owner), 2);
        Cv2.Rectangle(image, new Rect(0, 0, image.Cols, image.Rows), LineColor, 1);
        var (top, bottom) = (Px((table.Width - table.GoalWidth) / 2), Px((table.Width + table.GoalWidth) / 2));
        // Each goal in the colour of the player who defends it: Left's at x = 0.
        Cv2.Line(image, new Point(1, top), new Point(1, bottom), LeftColor, 3);
        Cv2.Line(image, new Point(image.Cols - 2, top), new Point(image.Cols - 2, bottom), RightColor, 3);
        return image;
    }

    /// <summary>
    /// The colour of every cell, <c>[row][column]</c>, null where the ball never was. Colours go by the square root of
    /// each cell's share of the hottest one: the ball spends most of its time at a few rods, and a linear scale leaves
    /// the rest of the field black.
    /// </summary>
    public static Scalar?[][] CellColours(HeatmapReport report)
    {
        var colours = new Scalar?[report.Rows][];
        for (var r = 0; r < report.Rows; r++) colours[r] = new Scalar?[report.Columns];
        var max = report.Seconds.SelectMany(row => row).DefaultIfEmpty(0).Max();
        if (max <= 0) return colours;

        using var levels = new Mat(report.Rows, report.Columns, MatType.CV_8UC1, Scalar.Black);
        for (var r = 0; r < report.Rows; r++)
        for (var c = 0; c < report.Columns; c++)
            levels.Set(r, c, (byte)Math.Round(255 * Math.Sqrt(report.Seconds[r][c] / max)));
        using var mapped = new Mat();
        Cv2.ApplyColorMap(levels, mapped, ColormapTypes.Inferno);
        for (var r = 0; r < report.Rows; r++)
        for (var c = 0; c < report.Columns; c++)
            if (report.Seconds[r][c] > 0)
            {
                var v = mapped.Get<Vec3b>(r, c);
                colours[r][c] = new Scalar(v.Item0, v.Item1, v.Item2);
            }
        return colours;
    }

    /// <summary>Renders the heatmap of <paramref name="result"/> into <paramref name="path"/> (PNG).</summary>
    public static void Save(FoosballResult result, TableModel table, HeatmapOptions options, string path)
    {
        using var image = Render(result.Heatmap, table, options);
        if (!Cv2.ImWrite(path, image)) throw new IOException($"cannot write {path}");
    }

    private static Scalar ColorOf(TableSide side) => side == TableSide.Left ? LeftColor : RightColor;
}
