using PitchWise.Foosball;
using PitchWise.Foosball.Vision.Analysis;
using PitchWise.Foosball.Vision.Detection;

namespace PitchWise.App.Core.Foosball;

/// <summary>
/// Where the App finds what a foosball analysis is made with: the configs of <c>configs/foosball</c>
/// and the detector they name.
/// </summary>
/// <param name="ConfigDirectory">Holds table, engine, tracker, rules and detector json.</param>
/// <param name="ModelRoot">Base of a relative <c>modelPath</c> in detector.json; the CLI resolves it against
/// the repo it is run from, the App against the repo it was built in.</param>
/// <param name="CreateDetector">Opens the detector; called on the analysis thread, disposed when the run ends.</param>
public sealed record FoosballSetup(string ConfigDirectory, string ModelRoot, Func<IFoosballDetector> CreateDetector)
{
    public AnalysisConfigs ConfigsFor(string video) =>
        AnalysisConfigs.FromDirectory(ConfigDirectory, AnalysisFolder.CalibrationForVideo(video));

    /// <summary>The configs of the repo the binaries came from, with the YOLO detector of its detector.json.</summary>
    /// <returns>Null when the App runs outside the repo and there are no configs to use.</returns>
    public static FoosballSetup? FromRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PitchWise.slnx")))
            dir = dir.Parent;
        if (dir is null) return null;

        var configs = Path.Combine(dir.FullName, "configs", "foosball");
        if (!Directory.Exists(configs)) return null;
        var root = dir.FullName;
        return new FoosballSetup(configs, root, () =>
        {
            var options = DetectorOptions.Load(Path.Combine(configs, "detector.json"));
            return new YoloOnnxDetector(options with { ModelPath = Path.Combine(root, options.ModelPath) });
        });
    }
}
