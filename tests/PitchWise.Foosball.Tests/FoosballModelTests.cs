using Microsoft.ML.OnnxRuntime;

namespace PitchWise.Foosball.Tests;

/// <summary>
/// Checks the exported foosball detector loads in ONNX Runtime with the shapes the detector
/// relies on. The model lives outside git, so the test skips when it is absent.
/// </summary>
public class FoosballModelTests
{
    private const int Width = 1280;
    private const int Height = 736; // 720 rounded up to the largest stride, 32
    private const int Classes = 2; // ball, figure

    [RequiresModelFact]
    public void ModelLoadsWithExpectedShapes()
    {
        using var session = new InferenceSession(FoosballModel.Path);

        var input = Assert.Single(session.InputMetadata).Value;
        Assert.Equal([1, 3, Height, Width], input.Dimensions);

        // YOLO11 head: per candidate box 4 coordinates + one score per class, over the
        // 160×92, 80×46, 40×23 grids at strides 8, 16, 32 of a 1280×736 input.
        var anchors = new[] { 8, 16, 32 }.Sum(stride => (Width / stride) * (Height / stride));
        var output = Assert.Single(session.OutputMetadata).Value;
        Assert.Equal([1, 4 + Classes, anchors], output.Dimensions);
    }
}
