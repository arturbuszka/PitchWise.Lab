using OpenCvSharp;
using PitchWise.Foosball.Vision.Analysis;

namespace PitchWise.Foosball.Tests;

public sealed class HeatmapImageTests
{
    private static readonly HeatmapOptions Options = new(CellSize: 0.015, PixelsPerMetre: 1000);

    // configs/foosball/table.json: 0.585 × 0.342 m, 39 × 23 cells of 15 px.
    private readonly TableModel _table = TableModel.Load(Path.Combine(AppContext.BaseDirectory, "table.json"));

    [Fact]
    public void ImageIsTheFieldAtScaleAndTheHottestCellIsBrightest()
    {
        var seconds = Empty();
        seconds[3][12] = 4.0;
        seconds[15][20] = 1.0;

        using var image = HeatmapImage.Render(Report(seconds), _table, Options);

        Assert.Equal((585, 342), (image.Cols, image.Rows));
        // Cell centres: column c at x = 15 c + 7, row r at y = 15 r + 7; columns 12, 20 and 30 are clear of the rod lines.
        var hot = Brightness(image, 12, 3);
        var warm = Brightness(image, 20, 15);
        var empty = Brightness(image, 30, 10);
        Assert.True(hot > warm && warm > empty, $"hot {hot}, warm {warm}, empty {empty}");
    }

    [Fact]
    public void EmptyMapRendersTheFieldOnly()
    {
        using var image = HeatmapImage.Render(Report(Empty()), _table, Options);

        Assert.Equal((585, 342), (image.Cols, image.Rows));
        Assert.Equal(Brightness(image, 30, 10), Brightness(image, 5, 5));
    }

    private static double[][] Empty() => Enumerable.Range(0, 23).Select(_ => new double[39]).ToArray();

    private static HeatmapReport Report(double[][] seconds) =>
        new(0.015, 39, 23, seconds, seconds.Sum(r => r.Sum()), 0.5, 0.5);

    private static int Brightness(Mat image, int column, int row)
    {
        var pixel = image.Get<Vec3b>(15 * row + 7, 15 * column + 7);
        return pixel.Item0 + pixel.Item1 + pixel.Item2;
    }
}
