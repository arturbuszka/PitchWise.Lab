using Avalonia.Controls;
using OpenCvSharp;
using PitchWise.App.Core.ViewModels;

namespace PitchWise.App.Views;

/// <summary>Shows the frames the running analysis hands out, as <see cref="FoosballPlayerView"/> does for playback.</summary>
public partial class FoosballLiveView : UserControl
{
    private FoosballLiveViewModel? _subscribed;

    public FoosballLiveView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Rebind();
        DetachedFromVisualTree += (_, _) => Unsubscribe();
    }

    private void Rebind()
    {
        Unsubscribe();
        if (DataContext is not FoosballLiveViewModel vm) return;

        vm.FrameReady += OnFrameReady;
        _subscribed = vm;
    }

    private void Unsubscribe()
    {
        if (_subscribed is null) return;
        _subscribed.FrameReady -= OnFrameReady;
        _subscribed = null;
    }

    /// <summary>Called on the analysis thread; blits before returning, since the analysis reuses the image.</summary>
    private void OnFrameReady(Mat frame) => Frame.Show(frame);
}
