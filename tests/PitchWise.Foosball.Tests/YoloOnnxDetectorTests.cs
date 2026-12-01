using OpenCvSharp;
using PitchWise.Foosball.Vision.Detection;

namespace PitchWise.Foosball.Tests;

/// <summary>
/// Runs the detector on labelled frames from the held-out video 5 (Data/frames, YOLO labels next
/// to each image). Runs on CPU so the result does not depend on the machine's GPU setup.
/// </summary>
public sealed class YoloOnnxDetectorTests : IDisposable
{
    private const float BallTolerancePx = 10;
    private const int FigureTolerance = 1;

    private readonly YoloOnnxDetector? _detector;

    public YoloOnnxDetectorTests()
    {
        if (FoosballModel.RepoRoot is null || !File.Exists(FoosballModel.Path)) return;
        var config = DetectorOptions.Load(Path.Combine(FoosballModel.RepoRoot, "configs/foosball/detector.json"));
        _detector = new YoloOnnxDetector(config with { ModelPath = FoosballModel.Path, UseGpu = false });
    }

    public void Dispose() => _detector?.Dispose();

    [RequiresModelFact]
    public void FindsTheLabelledBall()
    {
        // free ball, motion-blurred shot, ball partly under a figure, ball next to a hand
        foreach (var name in new[] { "free-0003", "fast-0282", "partial-0243", "hand-0014" })
        {
            var (detections, labels, _) = Run(name);
            var expected = Assert.Single(labels, l => l.Class == 0).Center;
            Assert.True(detections.Ball is not null, $"{name}: no ball detected");
            var distance = Distance(detections.Ball.Center, expected);
            Assert.True(distance <= BallTolerancePx, $"{name}: ball {distance:F1} px from the label");
        }
    }

    [RequiresModelFact]
    public void MeasuresEachPhase()
    {
        Run("free-0003");

        var timings = _detector!.Timings;
        Assert.True(timings.Letterbox > TimeSpan.Zero);
        Assert.True(timings.Inference > TimeSpan.Zero);
        Assert.True(timings.Decode > TimeSpan.Zero);
        Assert.Same(timings, ((IFoosballDetector)_detector).Timings);
    }

    [RequiresModelFact]
    public void ReportsNoBallWhenThereIsNone()
    {
        var (detections, _, _) = Run("noball-0089");
        Assert.Null(detections.Ball);
    }

    [RequiresModelFact]
    public void FindsTheLabelledFigures()
    {
        foreach (var name in new[] { "free-0003", "fast-0282", "partial-0243", "noball-0089" })
        {
            var (detections, labels, _) = Run(name);
            var expected = labels.Count(l => l.Class == 1);
            Assert.True(Math.Abs(detections.Figures.Count - expected) <= FigureTolerance,
                $"{name}: {detections.Figures.Count} figures, labelled {expected}");
        }
    }

    /// <summary>
    /// The reused buffers must give the same input as a fresh letterbox, also when the frame size
    /// changes between calls (the padding is painted per size).
    /// </summary>
    [RequiresModelFact]
    public void LetterboxMatchesTheBlobReference()
    {
        using var frame = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Data", "frames", "free-0003.jpg"));
        using var portrait = frame.Resize(new Size(600, 900));
        foreach (var image in new[] { frame, portrait, frame })
        {
            using var input = _detector!.Prepare(image); // disposed each time, so the same buffer comes back
            AssertMatchesReference(input, image);
        }
    }

    /// <summary>The input size comes from the model, so a 16:9 recording keeps the 2/3 scale of training.</summary>
    [RequiresModelFact]
    public void ReadsTheInputSizeFromTheModel()
    {
        Assert.Equal((1280, 736), (_detector!.InputWidth, _detector.InputHeight));

        using var frame = new Mat(1080, 1920, MatType.CV_8UC3, Scalar.All(0));
        using var input = _detector.Prepare(frame);
        Assert.Equal([1, 3, 736, 1280], input.Tensor.Dimensions.ToArray());
        Assert.Equal((2f / 3, 0f, 8f), (input.Scale, input.PadX, input.PadY));
    }

    /// <summary>Inputs prepared ahead (the reading thread) must not share a buffer until disposed.</summary>
    [RequiresModelFact]
    public void InputsInFlightKeepTheirOwnBuffer()
    {
        using var frame = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Data", "frames", "free-0003.jpg"));
        using var other = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Data", "frames", "noball-0089.jpg"));

        using var first = _detector!.Prepare(frame);
        using var second = _detector.Prepare(other);

        AssertMatchesReference(first, frame);
        AssertMatchesReference(second, other);
        Assert.Equal(Run("free-0003").Detections.Ball, _detector.Detect(frame, first).Ball);
    }

    private static void AssertMatchesReference(DetectorInput input, Mat image)
    {
        var (expected, expectedScale, expectedPadX, expectedPadY) = ReferenceLetterbox(image, input.Tensor.Dimensions[3], input.Tensor.Dimensions[2]);

        Assert.Equal((expectedScale, expectedPadX, expectedPadY), (input.Scale, input.PadX, input.PadY));
        var actual = input.Tensor.Buffer.Span;
        var worst = 0f;
        for (var i = 0; i < expected.Length; i++)
            worst = Math.Max(worst, Math.Abs(actual[i] - expected[i]));
        Assert.True(worst < 1e-6f, $"{image.Size()}: differs by {worst}");
    }

    /// <summary>The detector's letterbox before 3.11b1: new images and a blob per frame.</summary>
    private static (float[] Input, float Scale, float PadX, float PadY) ReferenceLetterbox(Mat image, int width, int height)
    {
        var scale = Math.Min((float)width / image.Width, (float)height / image.Height);
        var newW = (int)Math.Round(image.Width * scale);
        var newH = (int)Math.Round(image.Height * scale);
        var padX = (width - newW) / 2f;
        var padY = (height - newH) / 2f;
        using var resized = image.Resize(new Size(newW, newH));
        using var padded = new Mat();
        Cv2.CopyMakeBorder(resized, padded,
            (int)Math.Floor(padY), (int)Math.Ceiling(padY), (int)Math.Floor(padX), (int)Math.Ceiling(padX),
            BorderTypes.Constant, new Scalar(114, 114, 114));
        using var blob = OpenCvSharp.Dnn.CvDnn.BlobFromImage(padded, 1.0 / 255, swapRB: true, crop: false);
        var values = new float[3 * width * height];
        System.Runtime.InteropServices.Marshal.Copy(blob.Data, values, 0, values.Length);
        return (values, scale, padX, padY);
    }

    private (FrameDetections Detections, List<Label> Labels, Size Size) Run(string name)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Data", "frames");
        using var image = Cv2.ImRead(Path.Combine(dir, name + ".jpg"));
        var labels = File.ReadAllLines(Path.Combine(dir, name + ".txt"))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length == 5)
            .Select(p => new Label(int.Parse(p[0]), new Point2f(
                float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture) * image.Width,
                float.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture) * image.Height)))
            .ToList();
        return (_detector!.Detect(image), labels, image.Size());
    }

    private static double Distance(Point2f a, Point2f b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>A YOLO label converted to pixels: class and box centre.</summary>
    private sealed record Label(int Class, Point2f Center);
}
