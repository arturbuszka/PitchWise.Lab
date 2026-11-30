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

    // Letterbox buffers, made once: allocating ~20 MB of input per frame cost more than the copy itself.
    // The input lives on the pinned heap so the plane Mats below can point straight into it.
    private readonly float[] _input;
    private readonly DenseTensor<float> _tensor;
    private readonly Mat _canvas;      // S×S BGR bytes, grey outside the frame
    private readonly Mat _canvasFloat; // the same in 0..1
    private readonly Mat[] _planes;    // R, G and B planes of _input, in that order
    private Size _frameSize;
    private Rect _frameArea;
    private float _scale;

    public YoloOnnxDetector(DetectorOptions options)
    {
        if (!File.Exists(options.ModelPath))
            throw new FileNotFoundException("Foosball model not found", options.ModelPath);
        _options = options;
        _session = CreateSession(options);
        _inputName = _session.InputMetadata.Keys.Single();

        var size = options.InputSize;
        var plane = size * size;
        _input = GC.AllocateArray<float>(3 * plane, pinned: true);
        _tensor = new DenseTensor<float>(_input, [1, 3, size, size]);
        _canvas = new Mat(size, size, MatType.CV_8UC3);
        _canvasFloat = new Mat(size, size, MatType.CV_32FC3);
        _planes = Enumerable.Range(0, 3)
            .Select(c => Mat.FromPixelData(size, size, MatType.CV_32FC1,
                System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(_input, c * plane)))
            .ToArray();
    }

    /// <summary>Which execution provider the session ended up on, for logs.</summary>
    public string Provider { get; private set; } = "CPU";

    public DetectorTimings Timings { get; } = new();

    public FrameDetections Detect(Mat image)
    {
        Timings.LetterboxClock.Start();
        var (input, scale, padX, padY) = Letterbox(image);
        Timings.LetterboxClock.Stop();

        Timings.InferenceClock.Start();
        using var results = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName, input)]);
        var output = (DenseTensor<float>)results[0].AsTensor<float>();
        Timings.InferenceClock.Stop();

        Timings.DecodeClock.Start();
        var detections = Decode(output, scale, padX, padY);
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

    /// <summary>
    /// Scales the frame to fit the square input and pads the rest with grey 114, as Ultralytics
    /// does in training. Stretching instead would squash a 16:9 frame and the round ball with it.
    /// </summary>
    /// <remarks>
    /// Writes into buffers owned by the detector, so the returned tensor is only valid until the next
    /// call. The padding is painted once per frame size; each frame only overwrites the area inside it.
    /// </remarks>
    internal (DenseTensor<float> Input, float Scale, float PadX, float PadY) Letterbox(Mat image)
    {
        var size = _options.InputSize;
        if (image.Size() != _frameSize)
        {
            _frameSize = image.Size();
            _scale = Math.Min((float)size / image.Width, (float)size / image.Height);
            var newW = (int)Math.Round(image.Width * _scale);
            var newH = (int)Math.Round(image.Height * _scale);
            _frameArea = new Rect((size - newW) / 2, (size - newH) / 2, newW, newH);
            _canvas.SetTo(new Scalar(114, 114, 114));
        }

        // A sub-Mat of the right size and type: resize writes into it instead of allocating.
        using (var area = new Mat(_canvas, _frameArea))
            Cv2.Resize(image, area, _frameArea.Size);

        // BGR to RGB, 0..1, HWC to CHW: scale all three channels at once, then scatter them into the planes.
        _canvas.ConvertTo(_canvasFloat, MatType.CV_32FC3, 1.0 / 255);
        Cv2.MixChannels([_canvasFloat], _planes, [2, 0, 1, 1, 0, 2]);

        var padX = (size - _frameArea.Width) / 2f;
        var padY = (size - _frameArea.Height) / 2f;
        return (_tensor, _scale, padX, padY);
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
        foreach (var plane in _planes) plane.Dispose();
        _canvasFloat.Dispose();
        _canvas.Dispose();
    }
}
