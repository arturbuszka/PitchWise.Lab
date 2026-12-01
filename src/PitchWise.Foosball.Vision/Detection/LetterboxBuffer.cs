using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace PitchWise.Foosball.Vision.Detection;

/// <summary>
/// Everything one letterboxed input needs, made once and reused: allocating ~20 MB of input per frame
/// cost more than the copy itself. The detector keeps a few, so the next frame can be prepared while
/// the network still reads the previous one.
/// </summary>
internal sealed class LetterboxBuffer : IDisposable
{
    private readonly int _width;
    private readonly int _height;
    // On the pinned heap, so the plane Mats can point straight into it.
    private readonly float[] _input;
    private readonly Mat _canvas;      // input-sized BGR bytes, grey outside the frame
    private readonly Mat _canvasFloat; // the same in 0..1
    private readonly Mat[] _planes;    // R, G and B planes of _input, in that order
    private Size _frameSize;
    private Rect _frameArea;
    private float _scale;

    public LetterboxBuffer(int width, int height)
    {
        _width = width;
        _height = height;
        var plane = width * height;
        _input = GC.AllocateArray<float>(3 * plane, pinned: true);
        Tensor = new DenseTensor<float>(_input, [1, 3, height, width]);
        _canvas = new Mat(height, width, MatType.CV_8UC3);
        _canvasFloat = new Mat(height, width, MatType.CV_32FC3);
        _planes = Enumerable.Range(0, 3)
            .Select(c => Mat.FromPixelData(height, width, MatType.CV_32FC1,
                System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(_input, c * plane)))
            .ToArray();
    }

    public DenseTensor<float> Tensor { get; }

    /// <summary>
    /// Scales the frame to fit the input and pads the rest with grey 114, as Ultralytics does. Stretching
    /// instead would squash the round ball. With a 1280×736 input a 16:9 frame keeps the scale it had in
    /// the square 1280 one the model was trained at, so only the padding shrinks.
    /// The padding is painted once per frame size; each frame only overwrites the area inside it.
    /// </summary>
    public (float Scale, float PadX, float PadY) Fill(Mat image)
    {
        if (image.Size() != _frameSize)
        {
            _frameSize = image.Size();
            _scale = Math.Min((float)_width / image.Width, (float)_height / image.Height);
            var newW = (int)Math.Round(image.Width * _scale);
            var newH = (int)Math.Round(image.Height * _scale);
            _frameArea = new Rect((_width - newW) / 2, (_height - newH) / 2, newW, newH);
            _canvas.SetTo(new Scalar(114, 114, 114));
        }

        // A sub-Mat of the right size and type: resize writes into it instead of allocating.
        using (var area = new Mat(_canvas, _frameArea))
            Cv2.Resize(image, area, _frameArea.Size);

        // BGR to RGB, 0..1, HWC to CHW: scale all three channels at once, then scatter them into the planes.
        _canvas.ConvertTo(_canvasFloat, MatType.CV_32FC3, 1.0 / 255);
        Cv2.MixChannels([_canvasFloat], _planes, [2, 0, 1, 1, 0, 2]);

        return (_scale, (_width - _frameArea.Width) / 2f, (_height - _frameArea.Height) / 2f);
    }

    public void Dispose()
    {
        foreach (var plane in _planes) plane.Dispose();
        _canvasFloat.Dispose();
        _canvas.Dispose();
    }
}
