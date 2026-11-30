using Microsoft.ML.OnnxRuntime.Tensors;

namespace PitchWise.Foosball.Vision.Detection;

/// <summary>
/// A frame already turned into the network's input by <see cref="IFoosballDetector.Prepare"/>, so that
/// work can run on another thread than the network. Dispose it once detected: that hands its buffer
/// back to the detector.
/// </summary>
public sealed class DetectorInput : IDisposable
{
    private Action? _release;

    internal DetectorInput(DenseTensor<float> tensor, float scale, float padX, float padY, Action? release)
    {
        Tensor = tensor;
        Scale = scale;
        PadX = padX;
        PadY = padY;
        _release = release;
    }

    internal DenseTensor<float> Tensor { get; }

    /// <summary>Frame pixels to input pixels.</summary>
    internal float Scale { get; }

    internal float PadX { get; }
    internal float PadY { get; }

    public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
}
