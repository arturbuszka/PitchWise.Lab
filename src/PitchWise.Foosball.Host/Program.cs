using System.Text.Json;
using System.Text.Json.Serialization;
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

if (live.Record || live.Clips)
{
    try
    {
        MatchRecorder.FindProgram("ffmpeg");
        MatchRecorder.FindProgram("setsid");
        if (live.Clips) MatchRecorder.FindProgram("nice");
    }
    catch (FileNotFoundException e)
    {
        Console.Error.WriteLine($"{e.Message}: install it or set \"record\" and \"clips\" to false in {Path.Combine(Configs, "live.json")}");
        return 1;
    }
}

// The page lies beside the program, while configs and matches are relative to the working directory.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
builder.WebHost.UseUrls(live.Url);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning); // not a line for every request among the goals
builder.Services.AddSignalR().AddJsonProtocol(json =>
    json.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddSingleton(new MatchSetup(live, AnalysisConfigs.FromDirectory(Configs, calibration),
    Path.Combine(Configs, "detector.json"), Path.Combine(Configs, "camera.json"), video));
builder.Services.AddSingleton(new MatchBoard(live.RankingSize));
builder.Services.AddSingleton<MatchControl>();
builder.Services.AddSingleton(services => new TablePlayers(services.GetRequiredService<MatchSetup>().MatchesDirectory,
    services.GetRequiredService<MatchBoard>(), services.GetRequiredService<ILogger<TablePlayers>>()));
builder.Services.AddHostedService<BoardSender>();
builder.Services.AddHostedService<MatchService>();

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapHub<BoardHub>(BoardHub.Path);
// Ranges: without them a browser cannot jump to the goal.
app.MapGet(ClipFiles.Route, (string match, int goal, MatchSetup setup) => ClipFiles.Find(setup.MatchesDirectory, match, goal) is { } path
    ? Results.File(path, "video/mp4", enableRangeProcessing: true)
    : Results.NotFound());
app.Run();
return Environment.ExitCode;
