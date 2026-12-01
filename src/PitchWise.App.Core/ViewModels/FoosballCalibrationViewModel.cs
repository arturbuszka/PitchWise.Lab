using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenCvSharp;
using PitchWise.App.Core.Foosball;
using PitchWise.Foosball;
using PitchWise.Foosball.Vision.Calibration;

namespace PitchWise.App.Core.ViewModels;

/// <summary>
/// Makes a recording's <c>film.calib.json</c> by clicking the playfield corners on one of its frames:
/// two at the yellow (Left) goal, then two at the red one. Once the four make a table, its outline and
/// rods are drawn over the frame to check against, and Save writes the file.
/// </summary>
public sealed partial class FoosballCalibrationViewModel : ViewModelBase, IDisposable
{
    private const int LoupeSource = 40;   // image pixels shown around the loupe's centre
    private const int LoupeSize = 320;    // drawn 8×, beside the frame rather than over it

    private readonly Mat _frame;
    private readonly Mat _canvas = new();
    private readonly Mat _loupe = new(LoupeSize, LoupeSize, MatType.CV_8UC3);
    private Point2f? _loupeCentre;
    private readonly TableModel _table;
    private readonly List<Point2f> _clicks = [];

    private FoosballCalibrationViewModel(string video, Mat frame, TableModel table, string? previous)
    {
        Video = video;
        Title = Path.GetFileName(video);
        CalibrationPath = AnalysisFolder.CalibrationForVideo(video);
        _frame = frame;
        _table = table;
        Previous = previous;
        UpdateState();
    }

    /// <summary>Reads a frame of <paramref name="video"/> and any calibration to start from; blocks on decoding.</summary>
    public static FoosballCalibrationViewModel Open(string video, FoosballSetup setup)
    {
        var table = TableModel.Load(Path.Combine(setup.ConfigDirectory, "table.json"));
        using var capture = new VideoCapture(video);
        if (!capture.IsOpened()) throw new IOException($"Cannot open {video}");
        // a second in, past a hand that may still be leaving the table after starting the recording
        capture.Set(VideoCaptureProperties.PosMsec, 1000);
        var frame = new Mat();
        if (!capture.Read(frame) || frame.Empty())
        {
            capture.Set(VideoCaptureProperties.PosFrames, 0);
            if (!capture.Read(frame) || frame.Empty()) throw new IOException($"No frames in {video}");
        }

        var own = AnalysisFolder.CalibrationForVideo(video);
        var previous = File.Exists(own) ? own : NewestSibling(video, own);
        var vm = new FoosballCalibrationViewModel(video, frame, table, previous);
        if (previous == own) vm.UsePrevious(); // recalibrating: start from what is there
        return vm;
    }

    /// <summary>The newest calibration beside the recording, likely made with the camera where it still is.</summary>
    private static string? NewestSibling(string video, string own) =>
        Path.GetDirectoryName(Path.GetFullPath(video)) is { } dir
            ? new DirectoryInfo(dir).EnumerateFiles("*.calib.json")
                .Where(f => f.FullName != own)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Select(f => f.FullName)
                .FirstOrDefault()
            : null;

    public string Video { get; }

    public string Title { get; }

    /// <summary>Where Save writes, beside the recording.</summary>
    public string CalibrationPath { get; }

    public Size ImageSize => _frame.Size();

    /// <summary>A calibration to start from: this recording's own, or the newest of another one beside it.</summary>
    public string? Previous { get; }

    public bool HasPrevious => Previous is not null;

    public string PreviousText => Previous is null ? "" : $"Use {Path.GetFileName(Previous)}";

    /// <summary>Raised with the frame and the marks drawn over it; copy the pixels out before returning.</summary>
    public event Action<Mat>? FrameReady;

    /// <summary>Raised with the magnified surroundings of the pointer or the active corner; copy the pixels out before returning.</summary>
    public event Action<Mat>? LoupeReady;

    /// <summary>The loupe takes the place of the job list on the left; off gives the list back.</summary>
    [ObservableProperty] private bool _showLoupe = true;

    [ObservableProperty] private string _loupeText = "Move the pointer over the frame";

    /// <summary>Raised once the calibration file is written.</summary>
    public event Action<string>? Saved;

    [ObservableProperty] private string _prompt = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _canSave;

    /// <summary>Corners in click order: two at the Left goal, then two at the Right.</summary>
    public IReadOnlyList<Point2f> Clicks => _clicks;

    /// <summary>Adds a corner at an image pixel; once all four are placed, a click moves the nearest one.</summary>
    public void Click(double x, double y)
    {
        var p = new Point2f((float)x, (float)y);
        if (_clicks.Count < 4)
        {
            _clicks.Add(p);
            Active = _clicks.Count - 1;
        }
        else
        {
            // in place: a corner's slot says which goal it is at
            Active = Enumerable.Range(0, 4).MinBy(i => Distance(_clicks[i], p));
            _clicks[Active] = p;
        }
        _loupeCentre = null;
        Changed();
    }

    /// <summary>Moves the active corner by whole image pixels, for what a click cannot hit.</summary>
    public void Nudge(int dx, int dy)
    {
        if (Active < 0 || Active >= _clicks.Count) return;
        var c = _clicks[Active];
        _clicks[Active] = new Point2f(c.X + dx, c.Y + dy);
        _loupeCentre = null;
        Changed();
    }

    /// <summary>Shows the pointer's surroundings in the loupe, so a corner can be aimed before the click.</summary>
    public void Hover(double x, double y)
    {
        _loupeCentre = new Point2f((float)x, (float)y);
        DrawLoupe();
    }

    /// <summary>The pointer left the frame: the loupe goes back to the active corner.</summary>
    public void HoverEnd()
    {
        _loupeCentre = null;
        DrawLoupe();
    }

    /// <summary>The corner the arrow keys move, and the loupe shows when the pointer is not over the frame.</summary>
    public int Active { get; private set; } = -1;

    [RelayCommand]
    private void Undo()
    {
        if (_clicks.Count == 0) return;
        _clicks.RemoveAt(_clicks.Count - 1);
        Active = _clicks.Count - 1;
        _loupeCentre = null;
        Changed();
    }

    [RelayCommand]
    private void Reset()
    {
        _clicks.Clear();
        Active = -1;
        Changed();
    }

    [RelayCommand]
    public void UsePrevious()
    {
        if (Previous is null) return;
        try
        {
            var corners = TableCalibration.Load(Previous, ImageSize, _table).Corners;
            _clicks.Clear();
            _clicks.AddRange([corners[0], corners[3], corners[1], corners[2]]);
            Active = -1;
            Changed();
        }
        catch (Exception e)
        {
            Prompt = $"Cannot use {Path.GetFileName(Previous)}: {e.Message}";
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (Ordered() is not { } corners) return;
        TableCalibration.FromCorners(corners, ImageSize, _table).Save(CalibrationPath);
        Saved?.Invoke(CalibrationPath);
    }

    /// <summary>Draws the frame with the marks and raises <see cref="FrameReady"/>.</summary>
    public void Redraw()
    {
        _frame.CopyTo(_canvas);
        var ordered = Ordered();
        if (ordered is not null) DrawTable(_canvas, ordered);
        for (var i = 0; i < _clicks.Count; i++)
        {
            var colour = i < 2 ? new Scalar(0, 220, 255) : new Scalar(60, 60, 255); // yellow, red (BGR)
            var p = new Point((int)Math.Round(_clicks[i].X), (int)Math.Round(_clicks[i].Y));
            DrawMarker(_canvas, p, colour, 4, 14, 2);
            Cv2.PutText(_canvas, i < 2 ? "L" : "R", p + new Point(12, -12), HersheyFonts.HersheySimplex, 0.9, colour, 2, LineTypes.AntiAlias);
        }
        FrameReady?.Invoke(_canvas);
        DrawLoupe();
    }

    /// <summary>Shows the loupe again, e.g. after its panel was hidden and shown.</summary>
    public void RedrawLoupe() => DrawLoupe();

    private void DrawTable(Mat image, Point2f[] corners)
    {
        var calibration = TableCalibration.FromCorners(corners, ImageSize, _table);
        Point ToImage(double x, double y)
        {
            var p = calibration.ToImage(new Point2d(x, y));
            return new Point((int)Math.Round(p.X), (int)Math.Round(p.Y));
        }

        var green = new Scalar(80, 255, 80);
        Point[] outline = [ToImage(0, 0), ToImage(_table.Length, 0), ToImage(_table.Length, _table.Width), ToImage(0, _table.Width)];
        Cv2.Polylines(image, [outline], true, green, 1, LineTypes.AntiAlias);
        // rods are drawn on the playfield plane: the rods themselves are higher, so they sit a little
        // outward of these lines towards the frame edges; the lines should run along them, parallel
        foreach (var rod in _table.Rods)
            Cv2.Line(image, ToImage(rod.X, 0), ToImage(rod.X, _table.Width), green, 1, LineTypes.AntiAlias);
        Cv2.PutText(image, "L", ToImage(0.02, _table.Width / 2) + new Point(-8, 8), HersheyFonts.HersheySimplex, 1.0,
            new Scalar(0, 220, 255), 2, LineTypes.AntiAlias);
    }

    /// <summary>A cross with a gap in the middle, so the marked pixel itself stays visible.</summary>
    private static void DrawMarker(Mat image, Point p, Scalar colour, int gap, int arm, int thickness)
    {
        Cv2.Line(image, p + new Point(-arm, 0), p + new Point(-gap, 0), colour, thickness, LineTypes.AntiAlias);
        Cv2.Line(image, p + new Point(gap, 0), p + new Point(arm, 0), colour, thickness, LineTypes.AntiAlias);
        Cv2.Line(image, p + new Point(0, -arm), p + new Point(0, -gap), colour, thickness, LineTypes.AntiAlias);
        Cv2.Line(image, p + new Point(0, gap), p + new Point(0, arm), colour, thickness, LineTypes.AntiAlias);
    }

    /// <summary>
    /// The raw frame around the pointer, or around the active corner after a click or an arrow key,
    /// with the placed corners as thin crosses: the marks on the frame would hide the pixel being aimed at.
    /// </summary>
    private void DrawLoupe()
    {
        Point2f? centre = _loupeCentre ?? (Active >= 0 && Active < _clicks.Count ? _clicks[Active] : null);
        if (centre is not { } c)
        {
            _loupe.SetTo(Scalar.Black);
            LoupeText = "Move the pointer over the frame";
            LoupeReady?.Invoke(_loupe);
            return;
        }

        var half = LoupeSource / 2;
        var x = Math.Clamp((int)Math.Floor(c.X) - half, 0, _frame.Cols - LoupeSource);
        var y = Math.Clamp((int)Math.Floor(c.Y) - half, 0, _frame.Rows - LoupeSource);
        using (var crop = new Mat(_frame, new Rect(x, y, LoupeSource, LoupeSource)))
            Cv2.Resize(crop, _loupe, new Size(LoupeSize, LoupeSize), interpolation: InterpolationFlags.Nearest);

        const double scale = (double)LoupeSize / LoupeSource;
        Point ToLoupe(Point2f p) => new((int)((p.X - x + 0.5) * scale), (int)((p.Y - y + 0.5) * scale));
        for (var i = 0; i < _clicks.Count; i++)
            DrawMarker(_loupe, ToLoupe(_clicks[i]), i < 2 ? new Scalar(0, 220, 255) : new Scalar(60, 60, 255), 6, 40, 1);
        if (_loupeCentre is not null) DrawMarker(_loupe, ToLoupe(c), Scalar.White, 6, 40, 1);

        LoupeText = _loupeCentre is not null
            ? $"pointer at {c.X:F0}, {c.Y:F0}"
            : $"corner {Active + 1} ({(Active < 2 ? "L" : "R")}) at {c.X:F0}, {c.Y:F0}; arrow keys move it";
        LoupeReady?.Invoke(_loupe);
    }

    /// <summary>The clicks in <see cref="TableCalibration.FromCorners"/> order, or null until they make a table.</summary>
    private Point2f[]? Ordered()
    {
        if (_clicks.Count != 4) return null;
        var corners = TableCalibration.OrderCorners(_clicks[0], _clicks[1], _clicks[2], _clicks[3]);
        return TableCalibration.IsPlausible(corners) ? corners : null;
    }

    private void Changed()
    {
        UpdateState();
        Redraw();
    }

    private void UpdateState()
    {
        CanSave = Ordered() is not null;
        Prompt = _clicks.Count switch
        {
            0 => "Click a corner of the playfield at the yellow (L) goal, where the mat meets the wall",
            1 => "Click the other playfield corner at the yellow (L) goal",
            2 => "Click a playfield corner at the red (R) goal",
            3 => "Click the other playfield corner at the red (R) goal",
            _ when CanSave => "Check the green outline and rod lines lie on the table; arrow keys move the corner in the loupe on the left, a click moves the nearest one. Then Save",
            _ => "These corners do not make a table: Undo and click again",
        };
    }

    private static double Distance(Point2f a, Point2f b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public void Dispose()
    {
        _frame.Dispose();
        _canvas.Dispose();
        _loupe.Dispose();
    }
}
