using System.Text.Json;
using System.Text.Json.Serialization;

namespace PitchWise.Foosball.Vision.Frames;

/// <summary>Camera settings, read from <c>configs/foosball/camera.json</c>. Units are the camera's own (V4L2 controls).</summary>
/// <param name="Device">A <c>/dev/videoN</c> path, or part of the camera's name: the number changes when it is plugged in again.</param>
/// <param name="Width">Requested frame width in pixels.</param>
/// <param name="Height">Requested frame height in pixels.</param>
/// <param name="Fps">Requested frame rate.</param>
/// <param name="FourCC">Pixel format; MJPG, because raw YUYV is limited to 30 fps over USB 2.</param>
/// <param name="BufferCount">Frames the driver queues; more survives a slow reader for longer, but adds delay.</param>
/// <param name="Exposure">Manual exposure in the camera's own steps; null leaves its automatic exposure. V4L2 says 100 µs, but the DECXIN's steps are much shorter: at 120 fps it gets brighter up to about 520 (<c>docs/foosball/camera.md</c>).</param>
/// <param name="Gain">Sensor gain; null leaves it as it is.</param>
/// <param name="Focus">Fixed focus; null leaves the camera's autofocus, which may hunt over a still table.</param>
/// <param name="Stability">When the frame rate counts as stable; required in the file, optional only for code that never measures.</param>
public sealed record CameraOptions(
    [property: JsonRequired] string Device,
    [property: JsonRequired] int Width,
    [property: JsonRequired] int Height,
    [property: JsonRequired] double Fps,
    string FourCC = "MJPG",
    int BufferCount = 4,
    int? Exposure = null,
    int? Gain = null,
    int? Focus = null,
    [property: JsonRequired] FrameRateOptions? Stability = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // A misspelt key would silently leave a setting at the camera's default.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static CameraOptions Load(string path)
    {
        var options = JsonSerializer.Deserialize<CameraOptions>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Empty camera config {path}");
        if (options.Width <= 0 || options.Height <= 0 || options.Fps <= 0 || options.BufferCount <= 0)
            throw new InvalidDataException($"Width, height, fps and bufferCount must be positive in {path}");
        if (options.FourCC.Length != 4)
            throw new InvalidDataException($"FourCC must have four characters, got '{options.FourCC}' in {path}");
        if (options.Stability is null)
            throw new InvalidDataException($"Missing stability section in {path}");
        if (options.Exposure <= 0)
            throw new InvalidDataException($"Exposure must be positive in {path}");
        return options;
    }

    /// <summary>
    /// The device path for <see cref="Device"/>. A name matches the first capture node (V4L2 index 0) whose
    /// name contains it; a camera also has a metadata node with the same name, which gives no frames.
    /// </summary>
    /// <param name="sysRoot">Where Linux lists video devices; tests point it at a fake tree.</param>
    /// <exception cref="IOException">No connected camera has that name.</exception>
    public string ResolveDevice(string sysRoot = "/sys/class/video4linux")
    {
        if (Device.StartsWith("/dev/", StringComparison.Ordinal)) return Device;
        var match = (Directory.Exists(sysRoot) ? Directory.GetDirectories(sysRoot, "video*") : [])
            .Select(dir => (Dir: dir, Number: int.TryParse(Path.GetFileName(dir)["video".Length..], out var n) ? n : int.MaxValue))
            .OrderBy(d => d.Number)
            .FirstOrDefault(d => ReadLine(d.Dir, "name").Contains(Device, StringComparison.OrdinalIgnoreCase)
                && ReadLine(d.Dir, "index") == "0");
        return match.Dir is null
            ? throw new IOException($"No camera named '{Device}' is connected")
            : "/dev/" + Path.GetFileName(match.Dir);
    }

    private static string ReadLine(string dir, string file)
    {
        var path = Path.Combine(dir, file);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
    }
}
