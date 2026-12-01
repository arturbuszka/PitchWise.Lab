using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using OpenCvSharp.Dnn;

namespace PitchWise.Foosball.Vision.Detection;

/// <summary>
/// Runs the Ultralytics-exported foosball model (classes 0 ball, 1 figure) in ONNX Runtime.
/// Follows <c>PitchWise.GameState</c>'s person detector, which Foosball may not reference.
/// </summary>
public sealed class YoloOnnxDetector : IFoosballDetector
{
    private const int BallClass = 0;
    private const int FigureClass = 1;
    private const int Classes = 2;

    private readonly DetectorOptions _options;
    private readonly InferenceSession _session;
    private readonly string _inputName;

    // Buffers not in use; a new one is made when all are taken, so their number settles at how many
    // inputs are in flight at once (1 when detecting in one thread, about 4 with a decoding thread).
    private readonly System.Collections.Concurrent.ConcurrentBag<LetterboxBuffer> _free = [];
    private readonly System.Collections.Concurrent.ConcurrentBag<LetterboxBuffer> _all = [];

    public YoloOnnxDetector(DetectorOptions options)
    {
        if (!File.Exists(options.ModelPath))
            throw new FileNotFoundException("Foosball model not found", options.ModelPath);
        _options = options;
        _session = CreateSession(options);
        var (name, input) = _session.InputMetadata.Single();
        _inputName = name;
        // [1, 3, height, width]; an export with dynamic axes reports -1 and would need a size from config.
        if (input.Dimensions is not [1, 3, > 0 and var height, > 0 and var width])
            throw new InvalidDataException(
                $"{options.ModelPath}: expected a fixed [1, 3, H, W] input, got [{string.Join(", ", input.Dimensions)}]");
        InputWidth = width;
        InputHeight = height;
    }

    /// <summary>Input the model was exported with, e.g. 1280×736 for a 16:9 recording.</summary>
    public int InputWidth { get; }

    /// <inheritdoc cref="InputWidth"/>
    public int InputHeight { get; }

    /// <summary>Which execution provider the session ended up on, for logs.</summary>
    public string Provider { get; private set; } = "CPU";

    public DetectorTimings Timings { get; } = new();

    public FrameDetections Detect(Mat image)
    {
        using var input = Prepare(image);
        return Detect(image, input);
    }

    /// <summary>Letterboxes <paramref name="image"/>; safe to call from another thread than <see cref="Detect(Mat, DetectorInput?)"/>.</summary>
    public DetectorInput Prepare(Mat image)
    {
        if (!_free.TryTake(out var buffer))
        {
            buffer = new LetterboxBuffer(InputWidth, InputHeight);
            _all.Add(buffer);
        }
        Timings.LetterboxClock.Start();
        var (scale, padX, padY) = buffer.Fill(image);
        Timings.LetterboxClock.Stop();
        return new DetectorInput(buffer.Tensor, scale, padX, padY, () => _free.Add(buffer));
    }

    public FrameDetections Detect(Mat image, DetectorInput? input)
    {
        if (input is null) return Detect(image);

        Timings.InferenceClock.Start();
        using var results = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName, input.Tensor)]);
        var output = (DenseTensor<float>)results[0].AsTensor<float>();
        Timings.InferenceClock.Stop();

        Timings.DecodeClock.Start();
        var detections = Decode(output, input.Scale, input.PadX, input.PadY);
        Timings.DecodeClock.Stop();
        return detections;
    }

    /// <summary>
    /// Output is [1, 4 + classes, N]: per candidate cx, cy, w, h in input pixels, then one score
    /// per class. A candidate belongs to its highest-scoring class, so a yellow figure that also
    /// scores a little as ball does not count as a ball.
    /// </summary>
    private FrameDetections Decode(DenseTensor<float> output, float scale, float padX, float padY)
    {
        var n = output.Dimensions[2];
        if (output.Dimensions[1] != 4 + Classes)
            throw new InvalidDataException($"Expected {4 + Classes} output channels, got {output.Dimensions[1]}");
        var data = output.Buffer.Span;

        Detection? ball = null;
        var figureBoxes = new List<Rect2d>();
        var figureScores = new List<float>();
        for (var i = 0; i < n; i++)
        {
            var ballScore = data[(4 + BallClass) * n + i];
            var figureScore = data[(4 + FigureClass) * n + i];
            var isBall = ballScore >= figureScore;
            if (isBall ? ballScore < _options.BallMinConfidence : figureScore < _options.FigureMinConfidence)
                continue;

            // Undo the letterbox: remove the padding, then the resize.
            var w = data[2 * n + i] / scale;
            var h = data[3 * n + i] / scale;
            var x = (data[i] - padX) / scale - w / 2;
            var y = (data[n + i] - padY) / scale - h / 2;

            if (isBall)
            {
                if (ball is null || ballScore > ball.Confidence)
                    ball = new Detection(new Rect2f(x, y, w, h), ballScore);
            }
            else
            {
                figureBoxes.Add(new Rect2d(x, y, w, h));
                figureScores.Add(figureScore);
            }
        }

        CvDnn.NMSBoxes(figureBoxes, figureScores, _options.FigureMinConfidence, _options.NmsIou, out var keep);
        var figures = keep
            .Select(k => new Detection(new Rect2f((float)figureBoxes[k].X, (float)figureBoxes[k].Y,
                (float)figureBoxes[k].Width, (float)figureBoxes[k].Height), figureScores[k]))
            .ToList();
        return new FrameDetections(ball, figures);
    }

    private InferenceSession CreateSession(DetectorOptions options)
    {
        if (options.UseGpu && OperatingSystem.IsLinux())
        {
            try
            {
                var cuda = new SessionOptions();
                cuda.AppendExecutionProvider_CUDA();
                var session = new InferenceSession(options.ModelPath, cuda);
                Provider = "CUDA";
                return session;
            }
            catch (Exception e) when (e is OnnxRuntimeException or DllNotFoundException or EntryPointNotFoundException)
            {
                // CUDA libraries missing: still correct, only slower.
                Console.Error.WriteLine($"Foosball detector: CUDA unavailable, running on CPU ({e.Message})");
            }
        }
        return new InferenceSession(options.ModelPath);
    }

    public void Dispose()
    {
        _session.Dispose();
        foreach (var buffer in _all) buffer.Dispose();
    }
}
