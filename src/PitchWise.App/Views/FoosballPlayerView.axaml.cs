using Avalonia.Controls;
using PitchWise.App.Core.Playback;
using PitchWise.App.Core.ViewModels;

namespace PitchWise.App.Views;

/// <summary>Wires the playback loop's frames to the control that draws them, as <see cref="PlayerView"/> does.</summary>
public partial class FoosballPlayerView : UserControl
{
    private FoosballPlayerViewModel? _subscribed;

    public FoosballPlayerView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Rebind();
        DetachedFromVisualTree += (_, _) => Unsubscribe();
    }

    private void Rebind()
    {
        Unsubscribe();
        if (DataContext is not FoosballPlayerViewModel vm) return;

        vm.FrameReady += OnFrameReady;
        _subscribed = vm;
        vm.ShowFirstFrame();
    }

    private void Unsubscribe()
    {
        if (_subscribed is null) return;
        _subscribed.FrameReady -= OnFrameReady;
        _subscribed = null;
    }

    /// <summary>Called on the playback thread; blits before returning, as the loop requires.</summary>
    private void OnFrameReady(RenderedFrame frame) => Frame.Show(frame.Image);
}
