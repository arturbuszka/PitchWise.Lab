using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PitchWise.App.Core.Analysis;
using PitchWise.App.Core.Foosball;
using PitchWise.App.Core.Playback;
using PitchWise.App.Core.Services;
using PitchWise.App.Core.Tuning;
using PitchWise.App.Core.Workspace;
using PitchWise.Foosball;

namespace PitchWise.App.Core.ViewModels;

/// <summary>
/// The main window: the job queue down one side, and either the new-analysis form or an open
/// analysis on the other.
/// </summary>
public sealed partial class ShellViewModel : ViewModelBase, IDisposable
{
    private readonly IWorkspaceStore _store;
    private readonly IFrameSourceFactory _frameSources;
    private readonly IUiDispatcher _ui;
    private readonly Func<IFrameClock> _clockFactory;
    private readonly ITuningService _tuning;
    private readonly IFileDialogService _dialogs;
    private readonly Func<FoosballSetup?> _foosballSetup;

    /// <summary>A closed live analysis may still be finishing its frame; the next one waits for it, as both write the same folder.</summary>
    private Task _lastFoosballRun = Task.CompletedTask;

    /// <param name="clockFactory">
    /// A factory, not a clock: each playback loop paces from its own last-frame timestamp, so
    /// every analysis opened needs a fresh one.
    /// </param>
    public ShellViewModel(JobQueueViewModel queue, NewAnalysisViewModel newAnalysis,
        IWorkspaceStore store, IFrameSourceFactory frameSources, IUiDispatcher ui,
        Func<IFrameClock> clockFactory, ITuningService tuning, IFileDialogService dialogs,
        Func<FoosballSetup?> foosballSetup)
    {
        Queue = queue;
        NewAnalysis = newAnalysis;
        _store = store;
        _frameSources = frameSources;
        _ui = ui;
        _clockFactory = clockFactory;
        _tuning = tuning;
        _dialogs = dialogs;
        _foosballSetup = foosballSetup;

        Queue.LoadExisting();
    }

    public JobQueueViewModel Queue { get; }

    public NewAnalysisViewModel NewAnalysis { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenAnalysis), nameof(HasNothingOpen))]
    private AnalysisViewModel? _analysis;

    /// <summary>An opened foosball analysis; shown in place of a football one, never beside it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenFoosball), nameof(HasNothingOpen))]
    private FoosballPlayerViewModel? _foosball;

    /// <summary>A foosball recording being analysed, with its live view.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFoosballLive), nameof(HasNothingOpen))]
    private FoosballLiveViewModel? _foosballLive;

    [ObservableProperty] private string _statusMessage = "Ready";

    [ObservableProperty] private bool _isOpening;

    public bool HasOpenAnalysis => Analysis is not null;

    public bool HasOpenFoosball => Foosball is not null;

    /// <summary>A foosball recording whose playfield corners are being clicked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFoosballCalibration), nameof(HasNothingOpen), nameof(ShowLoupe), nameof(ShowQueue))]
    private FoosballCalibrationViewModel? _foosballCalibration;

    /// <summary>The left column shows the calibration's loupe while there is one and it is switched on, else the job list.</summary>
    public bool ShowLoupe => FoosballCalibration is { ShowLoupe: true };

    public bool ShowQueue => !ShowLoupe;

    partial void OnFoosballCalibrationChanged(FoosballCalibrationViewModel? oldValue, FoosballCalibrationViewModel? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= OnCalibrationPropertyChanged;
        if (newValue is not null) newValue.PropertyChanged += OnCalibrationPropertyChanged;
    }

    private void OnCalibrationPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FoosballCalibrationViewModel.ShowLoupe)) return;
        OnPropertyChanged(nameof(ShowLoupe));
        OnPropertyChanged(nameof(ShowQueue));
    }

    public bool HasFoosballLive => FoosballLive is not null;

    public bool HasFoosballCalibration => FoosballCalibration is not null;

    public bool HasNothingOpen => Analysis is null && Foosball is null && FoosballLive is null && FoosballCalibration is null;

    /// <summary>Recordings the foosball picker offers.</summary>
    public static IReadOnlyList<string> VideoPatterns { get; } = ["*.mp4", "*.MP4", "*.mov", "*.MOV", "*.avi", "*.mkv"];

    /// <summary>Loads a finished job's results and shows them.</summary>
    [RelayCommand]
    public async Task OpenJobAsync(JobViewModel? job)
    {
        if (job is null || !job.IsBrowsable || IsOpening) return;

        IsOpening = true;
        StatusMessage = $"Opening {job.DisplayName}…";
        try
        {
            // reading a run's detections is hundreds of milliseconds of json; off the UI thread
            var session = await Task.Run(() =>
                AnalysisSession.Open(_store, job.Paths, _frameSources));

            CloseAll();
            var analysis = new AnalysisViewModel(session, _ui, _clockFactory(), _tuning);
            Analysis = analysis;
            StatusMessage = session.Frames.SeekIsExact
                ? $"{job.DisplayName} — {session.Frames.FrameCount} frames"
                : $"{job.DisplayName} — frames deleted, seeking from the video is approximate";

            // milliseconds, but it reads the dump, so it does not belong in the constructor
            await analysis.LoadTimelineAsync();
        }
        catch (Exception e)
        {
            // an unopenable job is worth a message, not a crash
            StatusMessage = $"Could not open {job.DisplayName}: {e.Message}";
        }
        finally
        {
            IsOpening = false;
        }
    }

    /// <summary>
    /// Opens a foosball recording: its analysis when <c>film.foosball/</c> is finished, otherwise the
    /// live view that makes one.
    /// </summary>
    [RelayCommand]
    private async Task OpenFoosballAsync()
    {
        if (IsOpening) return;
        var video = await _dialogs.PickFileAsync("Choose a foosball recording", VideoPatterns);
        if (video is null) return;

        var folder = AnalysisFolder.ForVideo(video);
        if (File.Exists(Path.Combine(folder, AnalysisFolder.SessionFile)))
            await OpenFoosballPlayerAsync(folder);
        else if (File.Exists(AnalysisFolder.CalibrationForVideo(video)))
            ShowFoosballLive(video, start: true);
        else
            await ShowFoosballCalibrationAsync(video);
    }

    /// <summary>Clicks the corners again for the recording being analysed, e.g. after the camera moved.</summary>
    [RelayCommand]
    private async Task CalibrateFoosballAsync()
    {
        var video = FoosballLive?.Video ?? Foosball?.Video;
        if (video is not null) await ShowFoosballCalibrationAsync(video);
    }

    private async Task ShowFoosballCalibrationAsync(string video)
    {
        if (_foosballSetup() is not { } setup)
        {
            StatusMessage = "No configs/foosball: the App finds the foosball configs only in the repo it was built in";
            return;
        }
        IsOpening = true;
        try
        {
            var calibration = await Task.Run(() => FoosballCalibrationViewModel.Open(video, setup));
            CloseAll();
            calibration.Saved += _ => ShowFoosballLive(video, start: true);
            FoosballCalibration = calibration;
            StatusMessage = $"{calibration.Title}: no analysis without the playfield corners; they go to {calibration.CalibrationPath}";
        }
        catch (Exception e)
        {
            StatusMessage = $"Could not open {video}: {e.Message}";
        }
        finally
        {
            IsOpening = false;
        }
    }

    /// <summary>Analyses the open recording again, e.g. after a config change.</summary>
    [RelayCommand]
    private void RecomputeFoosball()
    {
        if (Foosball is null) return;
        ShowFoosballLive(Foosball.Video, start: true);
    }

    private void ShowFoosballLive(string video, bool start)
    {
        if (_foosballSetup() is not { } setup)
        {
            StatusMessage = "No configs/foosball: the App finds the foosball configs only in the repo it was built in";
            return;
        }
        CloseAll();
        var live = new FoosballLiveViewModel(video, setup, _ui, _lastFoosballRun);
        live.Finished += folder => _ = OpenFoosballPlayerAsync(folder);
        FoosballLive = live;
        StatusMessage = $"{live.Title}: analysis goes to {live.Folder}";
        if (start) live.Start();
    }

    private async Task OpenFoosballPlayerAsync(string folder)
    {
        IsOpening = true;
        StatusMessage = $"Opening {folder}…";
        try
        {
            // replays the whole world_state.jsonl, so off the UI thread
            var renderer = await Task.Run(() => FoosballFrameRenderer.Open(folder));
            CloseAll();
            Foosball = new FoosballPlayerViewModel(renderer, Path.GetFileName(folder.TrimEnd('/', '\\')), _ui, _clockFactory());
            StatusMessage = $"{Foosball.Title} — {renderer.FrameCount} frames @ {renderer.Fps:F1} fps";
        }
        catch (Exception e)
        {
            StatusMessage = $"Could not open {folder}: {e.Message}";
        }
        finally
        {
            IsOpening = false;
        }
    }

    [RelayCommand]
    private void CloseAnalysis()
    {
        CloseAll();
        StatusMessage = "Ready";
    }

    private void CloseAll()
    {
        Analysis?.Dispose();
        Analysis = null;
        Foosball?.Dispose();
        Foosball = null;
        FoosballCalibration?.Dispose();
        FoosballCalibration = null;
        if (FoosballLive is { } live)
        {
            live.Dispose();
            _lastFoosballRun = live.Running ?? _lastFoosballRun;
            FoosballLive = null;
        }
    }

    public void Dispose() => CloseAll();
}
