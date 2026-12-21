using PitchWise.Foosball;
using PitchWise.Foosball.Host;
using PitchWise.Foosball.Vision.Analysis;
using PitchWise.Foosball.Vision.Frames;

const string Configs = "configs/foosball";

string? video = null, calibration = null;
for (var i = 0; i < args.Length; i += 2)
{
    // Strict: a misspelt --video must not quietly start a match on the camera.
    if (i + 1 >= args.Length || args[i] is not ("--video" or "--calib"))
    {
        Console.Error.WriteLine("usage: PitchWise.Foosball.Host [--video <recording, MJPEG>] [--calib <calib.json>]");
        return 1;
    }
    if (args[i] == "--video") video = args[i + 1];
    else calibration = args[i + 1];
}

var live = LiveOptions.Load(Path.Combine(Configs, "live.json"));
calibration ??= video is null ? live.Calibration : AnalysisFolder.CalibrationForVideo(video);
if (!File.Exists(calibration))
{
    Console.Error.WriteLine($"no calibration {calibration}: make it with foosball calibrate or pass --calib <calib.json>");
    return 1;
}

if (live.Record)
{
    try
    {
        MatchRecorder.FindProgram("ffmpeg");
        MatchRecorder.FindProgram("setsid");
    }
    catch (FileNotFoundException e)
    {
        Console.Error.WriteLine($"{e.Message}: install it or set \"record\": false in {Path.Combine(Configs, "live.json")}");
        return 1;
    }
}

var builder = WebApplication.CreateBuilder();
builder.Services.AddSingleton(new MatchSetup(live, AnalysisConfigs.FromDirectory(Configs, calibration),
    Path.Combine(Configs, "detector.json"), Path.Combine(Configs, "camera.json"), video));
builder.Services.AddHostedService<MatchService>();
builder.Build().Run();
return Environment.ExitCode;
