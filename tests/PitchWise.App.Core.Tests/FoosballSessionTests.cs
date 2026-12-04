using OpenCvSharp;
using PitchWise.App.Core.Foosball;
using PitchWise.Engine;
using PitchWise.App.Core.ViewModels;
using PitchWise.Foosball;
using PitchWise.Foosball.Vision.Analysis;

namespace PitchWise.App.Core.Tests;

/// <summary>Builds a small analysis folder by hand, as <c>foosball analyze</c> would leave it.</summary>
public sealed class FoosballSessionTests : IDisposable
{
    private const double Length = 0.585, Width = 0.342;
    private static readonly Size ImageSize = new(800, 600);

    private readonly string _folder = Directory.CreateTempSubdirectory("foosball-session-").FullName;

    public FoosballSessionTests()
    {
        File.WriteAllText(Path.Combine(_folder, AnalysisFolder.TableFile), $$"""
            { "length": {{Length}}, "width": {{Width}}, "goalWidth": 0.1, "rods": [
              { "role": "Goalkeeper", "owner": "Left",  "x": 0.064, "figureCount": 1, "figureSpacing": 0 },
              { "role": "Goalkeeper", "owner": "Right", "x": 0.521, "figureCount": 1, "figureSpacing": 0 } ] }
            """);
        File.WriteAllText(Path.Combine(_folder, AnalysisFolder.EngineFile),
            """{ "minBallConfidence": 0.25, "maxBallSpeed": 30, "maxCoastSeconds": 0.5, "ballProcessNoise": 100, "ballMeasurementNoise": 0.003 }""");
        File.WriteAllText(Path.Combine(_folder, AnalysisFolder.TrackerFile),
            """{ "ballHeight": 0.017, "cameraHeight": 0.615, "outsideMargin": 0.03, "trailSeconds": 0.5 }""");
        File.WriteAllText(Path.Combine(_folder, AnalysisFolder.CalibrationFile),
            """{ "imageWidth": 800, "imageHeight": 600, "corners": [[100,100],[700,100],[700,450],[100,450]] }""");
        new AnalysisFolder("/recordings/film.mp4").Save(_folder);

        using var dump = WorldStateJsonl.TryCreate(Path.Combine(_folder, AnalysisFolder.WorldStateFile),
            new WorldStateJsonl.Header(240, 1, Length, Width, false))!;
        for (var i = 0; i < 24; i++)
        {
            var ball = i is >= 10 and < 14 ? BallObservation.Missing : new BallObservation(0.1 + i * 0.004, 0.17, 0.9, true);
            dump.Append(new FrameObservation(i, i / 240.0,
                [new PlayerObservation(FigureIdentity.Id(0, 0), PlayerRole.Goalkeeper, TeamId.A, 0.064, 0.171, 0.9)],
                ball, false));
        }
    }

    [Fact]
    public void OpensTheFolderAndReplaysTheBall()
    {
        var session = FoosballSession.Open(_folder, ImageSize);

        Assert.Equal("/recordings/film.mp4", session.VideoPath);
        Assert.Equal(24, session.Observations.Count);
        Assert.Equal(24, session.Balls.Count);
        Assert.False(session.Balls[5].Interpolated);
        Assert.True(session.Balls[12].Interpolated); // hidden frames are predicted
        Assert.Equal(0.1 + 12 * 0.004, session.Balls[12].X, 0.003);

        // 4 mm per frame at 240 fps is 3.46 km/h; unknown while the filter settles, kept through the short gap
        Assert.Equal(24, session.Speeds.Count);
        Assert.Null(session.Speeds[0]);
        Assert.Equal(3.46, session.Speeds[9]!.Value, 0.5);
        Assert.Equal(3.46, session.Speeds[12]!.Value, 0.5);
    }

    [Fact]
    public void RejectsAVideoOfAnotherSize()
    {
        Assert.Throws<InvalidDataException>(() => FoosballSession.Open(_folder, new Size(1920, 1080)));
    }

    [Fact]
    public void RejectsAFolderWithoutSession()
    {
        File.Delete(Path.Combine(_folder, AnalysisFolder.SessionFile));
        Assert.Throws<FileNotFoundException>(() => FoosballSession.Open(_folder, ImageSize));
    }

    [Theory]
    [InlineData(-1.0, 0)]
    [InlineData(0.0, 0)]
    [InlineData(5.4, 5)]   // frames are 1/240 s apart: nearest in time, either side
    [InlineData(5.6, 6)]
    [InlineData(99.0, 23)]
    public void FindsTheFrameNearestInTime(double frames, int expected)
    {
        var session = FoosballSession.Open(_folder, ImageSize);

        Assert.Equal(expected, session.IndexAt(TimeSpan.FromSeconds(frames / 240.0)));
    }

    [Fact]
    public void OverlayDrawsTheBallWhereItIsAndHonoursTheToggles()
    {
        var session = FoosballSession.Open(_folder, ImageSize);
        var overlay = new FoosballOverlay(session);
        var ball = session.Projection.ToImage(new Point2d(session.Balls[5].X, session.Balls[5].Y), 0.017);
        var onRing = new Point((int)Math.Round(ball.X) + 11, (int)Math.Round(ball.Y));

        using var all = new Mat(ImageSize, MatType.CV_8UC3, Scalar.Black);
        overlay.Draw(all, 5, new FoosballOverlayOptions());
        Assert.NotEqual(default, all.At<Vec3b>(onRing.Y, onRing.X));

        using var none = new Mat(ImageSize, MatType.CV_8UC3, Scalar.Black);
        overlay.Draw(none, 5, new FoosballOverlayOptions(false, false, false, false, false));
        Assert.Equal(0, Cv2.CountNonZero(none.CvtColor(ColorConversionCodes.BGR2GRAY)));
    }

    [Fact]
    public void MiniTableSitsInTheBottomRightCorner()
    {
        var session = FoosballSession.Open(_folder, ImageSize);
        using var image = new Mat(ImageSize, MatType.CV_8UC3, Scalar.Black);

        new FoosballOverlay(session).Draw(image, 5, new FoosballOverlayOptions(false, false, false, false, MiniTable: true));

        Assert.NotEqual(default, image.At<Vec3b>(ImageSize.Height - 30, ImageSize.Width - 30));
        Assert.Equal(default, image.At<Vec3b>(30, 30));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MiniTableIsTurnedLikeThePicture(bool cameraTurned)
    {
        if (cameraTurned) // the same table seen from the other side: x = 0 on the right of the picture
            File.WriteAllText(Path.Combine(_folder, AnalysisFolder.CalibrationFile),
                """{ "imageWidth": 800, "imageHeight": 600, "corners": [[700,450],[100,450],[100,100],[700,100]] }""");
        var session = FoosballSession.Open(_folder, ImageSize);
        using var image = new Mat(ImageSize, MatType.CV_8UC3, Scalar.Black);

        new FoosballOverlay(session).Draw(image, 0, new FoosballOverlayOptions(false, false, false, false, MiniTable: true));

        // The Left goal (team A, blue) sits on the side of the picture where x = 0 is.
        var miniLeft = ImageSize.Width - 12 - 300;
        var leftEdge = image.At<Vec3b>(ImageSize.Height - 12 - 85, miniLeft + 1);
        var rightEdge = image.At<Vec3b>(ImageSize.Height - 12 - 85, ImageSize.Width - 12 - 1);
        var (blue, red) = cameraTurned ? (rightEdge, leftEdge) : (leftEdge, rightEdge);
        Assert.True(blue.Item0 > 200 && blue.Item2 < 50, $"blue goal expected, got {blue}");
        Assert.True(red.Item2 > 200 && red.Item0 < 50, $"red goal expected, got {red}");
    }

    [Fact]
    public void ResultIsReadWhenUpToDate()
    {
        Assert.Null(FoosballSession.Open(_folder, ImageSize).Result); // no result.json

        File.WriteAllText(Path.Combine(_folder, AnalysisFolder.ResultFile), """{ "schema_version": 1, "fps": 240 }""");
        Assert.Null(FoosballSession.Open(_folder, ImageSize).Result); // from before the heatmap

        SaveResult();
        Assert.Equal(new Score(1, 2), FoosballSession.Open(_folder, ImageSize).Result!.Score);
    }

    [Fact]
    public void HeatmapLayerColoursTheMiniTableCellByCell()
    {
        var heatmap = SaveResult();
        var session = FoosballSession.Open(_folder, ImageSize);
        var hot = HeatmapImage.CellColours(heatmap)[1][2]!.Value;
        // Mini table: 300 px along 0.585 m from (488, 413), not turned; the hot cell (x 0.2-0.3, y 0.1-0.2) has its
        // centre at x 0.25, y 0.15.
        var centre = new Point(488 + (int)(0.25 * 300 / Length), 413 + (int)(0.15 * 300 / Length));

        using var with = new Mat(ImageSize, MatType.CV_8UC3, Scalar.Black);
        new FoosballOverlay(session).Draw(with, 0, new FoosballOverlayOptions(false, false, false, false, MiniTable: true, Heatmap: true));
        using var without = new Mat(ImageSize, MatType.CV_8UC3, Scalar.Black);
        new FoosballOverlay(session).Draw(without, 0, new FoosballOverlayOptions(false, false, false, false, MiniTable: true));

        Assert.Equal(new Vec3b((byte)hot.Val0, (byte)hot.Val1, (byte)hot.Val2), with.At<Vec3b>(centre.Y, centre.X));
        Assert.Equal(new Vec3b(40, 90, 40), without.At<Vec3b>(centre.Y, centre.X)); // the plain field
    }

    [Fact]
    public void SummaryReadsLeftThenRight()
    {
        var text = FoosballPlayerViewModel.Summary(new Players(
            new PlayerSummary(0, 2, 0, 7.7, 47.3, 0.365, 0.543), new PlayerSummary(2, 6, 2, null, 65.7, 0.508, 0.457)));

        Assert.Equal("L 0 : 2 R  ·  shots 2 (0) / 6 (2)  ·  fastest 7.7 / – km/h  ·  possession 37% / 51%  ·  " +
                     "ball on own half 54% / 46%", text);
    }

    /// <summary>A result with a 0.1 m heatmap (6 × 4 cells): most time in row 1, column 2, a little in the corner.</summary>
    private HeatmapReport SaveResult()
    {
        var seconds = Enumerable.Range(0, 4).Select(_ => new double[6]).ToArray();
        seconds[1][2] = 3.0;
        seconds[0][0] = 0.5;
        var heatmap = new HeatmapReport(0.1, 6, 4, seconds, 3.5, 0.6, 0.4);
        var share = new PossessionShare(1.0, 0.5);
        var summary = new PlayerSummary(1, 2, 1, 5.0, 1.0, 0.5, 0.6);
        new FoosballResult(FoosballResult.CurrentSchemaVersion, 240, 1, 2.0,
            new PossessionReport(2.0, share, share, new PossessionShare(0, 0), new PossessionShare(0, 0), [], 0, 0),
            [], new PlayerShots(2, 1, 5.0), new PlayerShots(0, 0, null), [], new Score(1, 2), heatmap,
            new Players(summary, summary)).Save(Path.Combine(_folder, AnalysisFolder.ResultFile));
        return heatmap;
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
