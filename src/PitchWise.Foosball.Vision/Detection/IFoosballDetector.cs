using OpenCvSharp;

namespace PitchWise.Foosball.Vision.Detection;

/// <summary>
/// Finds the ball and the figures on a single frame. An interface because the bar box may run the
/// model on a different runtime than ONNX Runtime on a PC.
/// </summary>
public interface IFoosballDetector : IDisposable
{
    /// <param name="image">BGR frame, as OpenCV decodes it.</param>
    FrameDetections Detect(Mat image);

    /// <summary>
    /// Turns the frame into the network's input ahead of <see cref="Detect(Mat, DetectorInput?)"/>, on a
    /// thread other than the network's. Null when the detector has nothing worth doing ahead.
    /// </summary>
    DetectorInput? Prepare(Mat image) => null;

    /// <summary>Detects on <paramref name="image"/>, whose input <paramref name="input"/> was prepared from it.</summary>
    FrameDetections Detect(Mat image, DetectorInput? input) => Detect(image);

    /// <summary>Per-phase times, for detectors that measure them.</summary>
    DetectorTimings? Timings => null;
}
