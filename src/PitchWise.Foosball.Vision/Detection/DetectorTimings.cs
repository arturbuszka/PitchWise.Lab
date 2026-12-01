using System.Diagnostics;

namespace PitchWise.Foosball.Vision.Detection;

/// <summary>
/// Time a detector spent in each phase since it was created, so a run can say whether the network or
/// the work around it is the bottleneck.
/// </summary>
/// <remarks>
/// On CUDA, <see cref="Inference"/> includes copying the input to the GPU and the output back, since
/// ONNX Runtime does both inside one Run call. <see cref="Letterbox"/> may run on a decoding thread,
/// alongside the other two, so the three need not add up to the time a frame took.
/// </remarks>
public sealed class DetectorTimings
{
    internal readonly Stopwatch LetterboxClock = new();
    internal readonly Stopwatch InferenceClock = new();
    internal readonly Stopwatch DecodeClock = new();

    /// <summary>Resizing, padding and converting the frame into the input tensor.</summary>
    public TimeSpan Letterbox => LetterboxClock.Elapsed;

    /// <summary>The network itself.</summary>
    public TimeSpan Inference => InferenceClock.Elapsed;

    /// <summary>Turning the output tensor into boxes, with NMS.</summary>
    public TimeSpan Decode => DecodeClock.Elapsed;
}
