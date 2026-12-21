using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PitchWise.App.Core.Foosball;
using PitchWise.App.Core.Playback;
using PitchWise.App.Core.Services;
using PitchWise.Foosball;

namespace PitchWise.App.Core.ViewModels;

/// <summary>An opened foosball analysis: recording with overlay, transport controls and layer toggles.</summary>
public sealed partial class FoosballPlayerViewModel : ViewModelBase, IDisposable
{
    private readonly FoosballFrameRenderer _renderer;
    private readonly PlaybackLoop _loop;
    private readonly IUiDispatcher _ui;

    /// <summary>Guards the scrub bar from seeking to the frame the loop just reported.</summary>
    private bool _updatingFromLoop;

    /// <param name="renderer">Owned from here on: disposed with the view-model.</param>
    public FoosballPlayerViewModel(FoosballFrameRenderer renderer, string title, IUiDispatcher ui, IFrameClock clock)
    {
        _renderer = renderer;
        _ui = ui;
        Title = title;
        FrameCount = renderer.FrameCount;
        _loop = new PlaybackLoop(renderer, clock, frame =>
        {
            FrameReady?.Invoke(frame);
            _ui.Post(() =>
            {
                _updatingFromLoop = true;
                CurrentFrame = frame.Index;
                _updatingFromLoop = false;
                OnPropertyChanged(nameof(PositionText)); // also when the index stays, e.g. after a redraw
            });
        });
    }

    /// <summary>Raised on the playback thread; the handler must copy the pixels out before returning.</summary>
    public event Action<RenderedFrame>? FrameReady;

    public string Title { get; }

    /// <summary>The analysed recording, for analysing it again.</summary>
    public string Video => _renderer.Session.VideoPath;

    public int FrameCount { get; }

    /// <summary>Slow rates first: 240 fps is more than a laptop decodes, so 1× plays slower than real time.</summary>
    public IReadOnlyList<double> Rates { get; } = [0.1, 0.25, 0.5, 1];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    private int _currentFrame;

    [ObservableProperty] private bool _isPlaying;

    [ObservableProperty] private double _rate = 0.25;

    [ObservableProperty] private bool _showBall = true;
    [ObservableProperty] private bool _showTrail = true;
    [ObservableProperty] private bool _showFigures = true;
    [ObservableProperty] private bool _showTable = true;
    [ObservableProperty] private bool _showMiniTable = true;
    [ObservableProperty] private bool _showHeatmap;

    /// <summary>Whether the folder has a result with the heatmap and player summary.</summary>
    public bool HasResult => _renderer.Session.Result is not null;

    /// <summary>The match at a glance, Left / Right, from <c>result.json</c>.</summary>
    public string SummaryText => _renderer.Session.Result is { } result
        ? Summary(result.Players)
        : "No up-to-date result.json: run foosball stats for the summary and heatmap";

    public static string Summary(Players players)
    {
        var (l, r) = (players.Left, players.Right);
        static string Kmh(PlayerSummary p) => p.FastestKmh is double kmh ? kmh.ToString("0.0", CultureInfo.InvariantCulture) : "–";
        static string Percent(double share) => (100 * share).ToString("0", CultureInfo.InvariantCulture) + "%";
        return $"L {l.Goals} : {r.Goals} R  ·  shots {l.Shots} ({l.OnTarget}) / {r.Shots} ({r.OnTarget})  ·  " +
               $"fastest {Kmh(l)} / {Kmh(r)} km/h  ·  possession {Percent(l.PossessionShare)} / {Percent(r.PossessionShare)}  ·  " +
               $"ball on own half {Percent(l.HalfShare)} / {Percent(r.HalfShare)}";
    }

    /// <summary>
    /// Match time of the frame shown, from its timestamp in the recording, not frame / fps: phone video does not keep
    /// even spacing. While a seek is under way, the time is still the previous frame's.
    /// </summary>
    public string PositionText =>
        $"{TimeSpan.FromSeconds(_renderer.ShownSeconds):mm\\:ss\\.fff}  ·  frame {CurrentFrame + 1}/{FrameCount}";

    public void ShowFirstFrame()
    {
        _loop.SetRate(Rate);
        _loop.SeekTo(0);
    }

    partial void OnCurrentFrameChanged(int value)
    {
        if (!_updatingFromLoop) _loop.SeekTo(value);
    }

    partial void OnRateChanged(double value) => _loop.SetRate(value);

    partial void OnShowBallChanged(bool value) => ApplyOverlay();
    partial void OnShowTrailChanged(bool value) => ApplyOverlay();
    partial void OnShowFiguresChanged(bool value) => ApplyOverlay();
    partial void OnShowTableChanged(bool value) => ApplyOverlay();
    partial void OnShowMiniTableChanged(bool value) => ApplyOverlay();
    partial void OnShowHeatmapChanged(bool value) => ApplyOverlay();

    private void ApplyOverlay()
    {
        _renderer.Options = new FoosballOverlayOptions(ShowBall, ShowTrail, ShowFigures, ShowTable, ShowMiniTable, ShowHeatmap);
        _loop.Redraw();
    }

    [RelayCommand]
    private void TogglePlay()
    {
        if (_loop.IsPlaying)
        {
            _loop.Pause();
            IsPlaying = false;
            return;
        }
        if (CurrentFrame >= FrameCount - 1) _loop.SeekTo(0);
        _loop.Play();
        IsPlaying = true;
    }

    [RelayCommand]
    private void StepBack() => Step(-1);

    [RelayCommand]
    private void StepForward() => Step(1);

    private void Step(int delta)
    {
        _loop.Step(delta);
        IsPlaying = false;
    }

    public void Dispose()
    {
        _loop.Dispose();
        _renderer.Dispose();
    }
}
