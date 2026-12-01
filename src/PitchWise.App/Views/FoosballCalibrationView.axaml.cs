using Avalonia.Controls;
using Avalonia.Input;
using OpenCvSharp;
using PitchWise.App.Core.ViewModels;

namespace PitchWise.App.Views;

/// <summary>Turns clicks and arrow keys into corners on the frame's pixels.</summary>
public partial class FoosballCalibrationView : UserControl
{
    private FoosballCalibrationViewModel? _subscribed;

    public FoosballCalibrationView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Rebind();
        DetachedFromVisualTree += (_, _) => Unsubscribe();
        Frame.PointerPressed += OnPointerPressed;
        Frame.PointerMoved += (_, e) =>
        {
            if (_subscribed is null) return;
            if (Frame.ToImage(e.GetPosition(Frame)) is { } pixel) _subscribed.Hover(pixel.X, pixel.Y);
            else _subscribed.HoverEnd();
        };
        Frame.PointerExited += (_, _) => _subscribed?.HoverEnd();
        KeyDown += OnKeyDown;
    }

    private void Rebind()
    {
        Unsubscribe();
        if (DataContext is not FoosballCalibrationViewModel vm) return;

        vm.FrameReady += OnFrameReady;
        _subscribed = vm;
        vm.Redraw();
        Focus();
    }

    private void Unsubscribe()
    {
        if (_subscribed is null) return;
        _subscribed.FrameReady -= OnFrameReady;
        _subscribed = null;
    }

    private void OnFrameReady(Mat frame) => Frame.Show(frame);

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_subscribed is null || !e.GetCurrentPoint(Frame).Properties.IsLeftButtonPressed) return;
        if (Frame.ToImage(e.GetPosition(Frame)) is { } pixel) _subscribed.Click(pixel.X, pixel.Y);
        Focus(); // keeps the arrow keys here rather than on the last button
        e.Handled = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_subscribed is null) return;
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 5 : 1;
        (int dx, int dy) = e.Key switch
        {
            Key.Left => (-step, 0),
            Key.Right => (step, 0),
            Key.Up => (0, -step),
            Key.Down => (0, step),
            _ => (0, 0),
        };
        if (dx == 0 && dy == 0) return;
        _subscribed.Nudge(dx, dy);
        e.Handled = true;
    }
}
