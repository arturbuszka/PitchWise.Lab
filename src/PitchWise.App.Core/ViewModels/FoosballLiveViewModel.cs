using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenCvSharp;
using PitchWise.App.Core.Foosball;
using PitchWise.App.Core.Services;
using PitchWise.Foosball;
using PitchWise.Foosball.Vision.Analysis;

namespace PitchWise.App.Core.ViewModels;

/// <summary>
/// Analyses a recording into its <c>.foosball</c> folder in the background and shows what the analysis
/// sees while it runs. When it finishes, <see cref="Finished"/> hands the folder to the shell, which
/// opens the player.
/// </summary>
public sealed partial class FoosballLiveViewModel : ViewModelBase, IDisposable
{
    /// <summary>About 10 fps on screen: the analysis runs at ~20, and every blit it waits for is analysis lost.</summary>
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(100);

    private readonly FoosballSetup _setup;
    private readonly IUiDispatcher _ui;
    private readonly Task _previous;
    private CancellationTokenSource? _run;
    private bool _disposed;

    /// <param name="previous">A stopped run on the same folder that may not have ended yet; this one waits for it.</param>
    public FoosballLiveViewModel(string video, FoosballSetup setup, IUiDispatcher ui, Task? previous = null)
    {
        _previous = previous ?? Task.CompletedTask;
        Video = Path.GetFullPath(video);
        Folder = AnalysisFolder.ForVideo(video);
        Title = Path.GetFileName(video);
        _setup = setup;
        _ui = ui;
    }

    public string Video { get; }

    public string Folder { get; }

    public string Title { get; }

    /// <summary>Raised on the analysis thread with the newest frame and its overlay; copy the pixels out before returning.</summary>
    public event Action<Mat>? FrameReady;

    /// <summary>Raised on the UI thread with the finished folder.</summary>
    public event Action<string>? Finished;

    /// <summary>Analyse only the start of the recording; 0 means all of it. For trying configs quickly.</summary>
    [ObservableProperty] private double _firstSeconds;

    /// <summary>Also write <c>render.mp4</c>, the recording with the overlay; the player does not need it, and it costs about a third of the run.</summary>
    [ObservableProperty] private bool _writeRender;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand))]
    private bool _isRunning;

    [ObservableProperty] private double _progress;

    [ObservableProperty] private string _statusText = "Not analysed yet";

    public bool IsIdle => !IsRunning;

    /// <summary>The running analysis, for tests and for waiting on it at shutdown.</summary>
    public Task? Running { get; private set; }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    public void Start()
    {
        if (IsRunning) return;
        var run = new CancellationTokenSource();
        _run = run;
        IsRunning = true;
        Progress = 0;
        StatusText = "Starting…";
        var seconds = FirstSeconds;
        var writeRender = WriteRender;
        Running = Task.Run(() => Analyse(seconds, writeRender, run.Token));
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    public void Stop() => _run?.Cancel();

    private async Task Analyse(double seconds, bool writeRender, CancellationToken cancellation)
    {
        string status;
        var finished = false;
        try
        {
            await _previous.ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            var maxFrames = 0;
            if (seconds > 0)
            {
                using var capture = new VideoCapture(Video);
                maxFrames = Math.Max(1, (int)Math.Round(seconds * capture.Fps));
            }

            using var detector = _setup.CreateDetector();
            var summary = FoosballAnalysis.RunToFolder(Video, Folder, _setup.ConfigsFor(Video), detector,
                maxFrames: maxFrames, cancellation: cancellation, writeRender: writeRender, frameInterval: FrameInterval,
                onFrame: (image, progress) =>
                {
                    FrameReady?.Invoke(image);
                    _ui.Post(() =>
                    {
                        Progress = progress.Fraction;
                        StatusText = $"{progress.Processed}/{progress.Planned} frames · {progress.FramesPerSecond:F1} fps";
                    });
                });

            var lost = summary.Processed > 0 ? 100.0 * summary.BallLost / summary.Processed : 0;
            status = $"Done: {summary.Processed} frames, ball lost {lost:F1}%";
            finished = true;
        }
        catch (OperationCanceledException)
        {
            status = "Stopped; the folder holds no finished analysis";
        }
        catch (Exception e)
        {
            status = $"Failed: {e.Message}";
        }

        await _ui.InvokeAsync(() =>
        {
            IsRunning = false;
            StatusText = status;
            if (finished && !_disposed)
            {
                Progress = 1;
                Finished?.Invoke(Folder);
            }
        });
    }

    /// <summary>Stops a run; it ends at its next frame and releases the detector itself.</summary>
    public void Dispose()
    {
        _disposed = true;
        _run?.Cancel();
    }
}
