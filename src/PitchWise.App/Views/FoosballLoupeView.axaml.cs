using Avalonia.Controls;
using OpenCvSharp;
using PitchWise.App.Core.ViewModels;

namespace PitchWise.App.Views;

/// <summary>Shows the calibration's loupe; placed by the shell, not found by the view locator.</summary>
public partial class FoosballLoupeView : UserControl
{
    private FoosballCalibrationViewModel? _subscribed;

    public FoosballLoupeView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Rebind();
        DetachedFromVisualTree += (_, _) => Unsubscribe();
    }

    private void Rebind()
    {
        Unsubscribe();
        if (DataContext is not FoosballCalibrationViewModel vm) return;

        vm.LoupeReady += OnLoupeReady;
        _subscribed = vm;
        vm.RedrawLoupe();
    }

    private void Unsubscribe()
    {
        if (_subscribed is null) return;
        _subscribed.LoupeReady -= OnLoupeReady;
        _subscribed = null;
    }

    private void OnLoupeReady(Mat image) => Loupe.Show(image);
}
