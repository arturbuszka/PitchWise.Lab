using OpenCvSharp;
using PitchWise.Engine;
using PitchWise.Foosball;
using PitchWise.Foosball.Vision.Analysis;

namespace PitchWise.App.Core.Foosball;

/// <summary>Which layers to draw. A class, not a struct: <c>new()</c> on a struct would skip the defaults and switch every layer off.</summary>
public sealed record FoosballOverlayOptions(
    bool Ball = true,
    bool Trail = true,
    bool Figures = true,
    bool Table = true,
    bool MiniTable = true,
    bool Heatmap = false);

/// <summary>
/// Draws one foosball frame's state onto the image: table outline, figures, the engine's ball with
/// its recent path, and a top-down mini table in the corner, like the radar of the football overlay.
/// </summary>
public sealed class FoosballOverlay
{
    private static readonly Scalar MeasuredColor = new(0, 255, 0);
    private static readonly Scalar PredictedColor = new(0, 128, 255);
    private static readonly Scalar TeamAColor = new(255, 160, 0); // blue: Left
    private static readonly Scalar TeamBColor = new(0, 0, 230); // red: Right
    private static readonly Scalar TableColor = new(0, 255, 255);
    private static readonly Scalar FieldColor = new(40, 90, 40);
    private static readonly Scalar HeatmapEmptyColor = new(48, 48, 48); // as in heatmap.png

    private const int MiniTableLength = 300; // pixels along the table's length
    private const int MiniTableMargin = 12;

    private readonly FoosballSession session;

    // The mini table is turned like the table in the picture, so left/right and up/down match the
    // video; drawn in table coordinates it looks rotated whenever the camera faces the other way.
    private readonly bool _lengthIsHorizontal;
    private readonly bool _flipX;
    private readonly bool _flipY;

    /// <summary>Colours of the whole match's heatmap, from the session's result; null without one.</summary>
    private readonly Scalar?[][]? _heatmap;

    public FoosballOverlay(FoosballSession session)
    {
        this.session = session;
        var t = session.Table;
        var alongX = session.Projection.ToImage(new Point2d(t.Length, t.Width / 2), 0)
                     - session.Projection.ToImage(new Point2d(0, t.Width / 2), 0);
        var alongY = session.Projection.ToImage(new Point2d(t.Length / 2, t.Width), 0)
                     - session.Projection.ToImage(new Point2d(t.Length / 2, 0), 0);
        _lengthIsHorizontal = Math.Abs(alongX.X) >= Math.Abs(alongX.Y);
        _flipX = (_lengthIsHorizontal ? alongX.X : alongX.Y) < 0;
        _flipY = (_lengthIsHorizontal ? alongY.Y : alongY.X) < 0;
        if (session.Result is { } result) _heatmap = HeatmapImage.CellColours(result.Heatmap);
    }

    public void Draw(Mat image, int index, FoosballOverlayOptions options)
    {
        if (index < 0 || index >= session.Observations.Count) return;
        var observation = session.Observations[index];
        var ball = session.Balls[index];

        if (options.Table) DrawTable(image);
        if (options.Figures)
            foreach (var p in observation.Players)
                Cv2.Circle(image, Pixel(p.X, p.Y, session.Tracker.RodHeight), 9, TeamColor(p.Team), 2);
        if (options.Trail) DrawTrail(image, index);
        if (options.Ball && ball.Confidence > 0)
        {
            var at = Pixel(ball.X, ball.Y, session.Tracker.BallHeight);
            Cv2.Circle(image, at, 11, BallColor(ball), 2);
            if (session.Speeds[index] is double kmh) DrawSpeed(image, at, kmh, BallColor(ball));
        }
        if (options.MiniTable) DrawMiniTable(image, observation, ball, options.Heatmap ? _heatmap : null);
    }

    private void DrawTable(Mat image)
    {
        var t = session.Table;
        Point[] corners = [Pixel(0, 0, 0), Pixel(t.Length, 0, 0), Pixel(t.Length, t.Width, 0), Pixel(0, t.Width, 0)];
        Cv2.Polylines(image, [corners], true, TableColor, 1);
        // An "L" by the Left goal, so a calibration with the corners in the wrong order shows at once.
        Cv2.PutText(image, "L", Pixel(0.01, t.Width / 2, 0), HersheyFonts.HersheySimplex, 1.0, TableColor, 2);
    }

    private void DrawTrail(Mat image, int index)
    {
        var now = session.Observations[index].TimestampSeconds;
        Point? previous = null;
        for (var i = index; i >= 0 && now - session.Observations[i].TimestampSeconds <= session.Tracker.TrailSeconds; i--)
        {
            var b = session.Balls[i];
            if (b.Confidence <= 0) break; // the path ends where the ball was lost
            var p = Pixel(b.X, b.Y, session.Tracker.BallHeight);
            if (previous is { } to) Cv2.Line(image, p, to, BallColor(b), 2);
            previous = p;
        }
    }

    private static void DrawSpeed(Mat image, Point ball, double kmh, Scalar color)
    {
        var text = $"{kmh:0.0} km/h";
        var at = ball + new Point(16, -16);
        Cv2.PutText(image, text, at, HersheyFonts.HersheySimplex, 0.8, Scalar.Black, 5);
        Cv2.PutText(image, text, at, HersheyFonts.HersheySimplex, 0.8, color, 2);
    }

    /// <param name="heatmap">Drawn as the field when given, cell by cell through the same turn as everything else.</param>
    private void DrawMiniTable(Mat image, FrameObservation observation, BallState ball, Scalar?[][]? heatmap)
    {
        var t = session.Table;
        var scale = MiniTableLength / t.Length;
        var (length, width) = (MiniTableLength, (int)Math.Round(t.Width * scale));
        var size = _lengthIsHorizontal ? new Size(length, width) : new Size(width, length);
        var origin = new Point(image.Width - size.Width - MiniTableMargin, image.Height - size.Height - MiniTableMargin);
        if (origin.X < 0 || origin.Y < 0) return; // image too small for it
        Point At(double x, double y)
        {
            var along = (int)Math.Round((_flipX ? t.Length - x : x) * scale);
            var across = (int)Math.Round((_flipY ? t.Width - y : y) * scale);
            return _lengthIsHorizontal
                ? new Point(origin.X + along, origin.Y + across)
                : new Point(origin.X + across, origin.Y + along);
        }

        Cv2.Rectangle(image, new Rect(origin, size), heatmap is null ? FieldColor : HeatmapEmptyColor, -1);
        if (heatmap is not null) DrawHeatmap(image, heatmap, At);
        Cv2.Rectangle(image, new Rect(origin, size), Scalar.White, 1);
        var g0 = (t.Width - t.GoalWidth) / 2;
        Cv2.Line(image, At(0, g0), At(0, g0 + t.GoalWidth), TeamAColor, 3);
        Cv2.Line(image, At(t.Length, g0), At(t.Length, g0 + t.GoalWidth), TeamBColor, 3);
        foreach (var rod in t.Rods)
            Cv2.Line(image, At(rod.X, 0), At(rod.X, t.Width), new Scalar(150, 150, 150), 1);
        foreach (var p in observation.Players)
            Cv2.Circle(image, At(p.X, p.Y), 4, TeamColor(p.Team), -1);
        if (ball.Confidence > 0)
            Cv2.Circle(image, At(ball.X, ball.Y), 5, BallColor(ball), -1);
    }

    private void DrawHeatmap(Mat image, Scalar?[][] colours, Func<double, double, Point> at)
    {
        var t = session.Table;
        var cell = session.Result!.Heatmap.CellSize;
        for (var r = 0; r < colours.Length; r++)
        for (var c = 0; c < colours[r].Length; c++)
        {
            if (colours[r][c] is not Scalar colour) continue;
            // The last row may stick out past the field.
            var a = at(c * cell, r * cell);
            var b = at(Math.Min((c + 1) * cell, t.Length), Math.Min((r + 1) * cell, t.Width));
            Cv2.Rectangle(image, new Point(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)),
                new Point(Math.Max(a.X, b.X) - 1, Math.Max(a.Y, b.Y) - 1), colour, -1);
        }
    }

    private Point Pixel(double x, double y, double height)
    {
        var p = session.Projection.ToImage(new Point2d(x, y), height);
        return new Point((int)Math.Round(p.X), (int)Math.Round(p.Y));
    }

    private static Scalar BallColor(BallState b) => b.Interpolated ? PredictedColor : MeasuredColor;

    private static Scalar TeamColor(TeamId team) => team == TeamId.A ? TeamAColor : TeamBColor;
}
