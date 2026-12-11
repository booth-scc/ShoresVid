using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ShoresVid.Prototype.OperatorScreen.Core;
using OperatorScreenState = ShoresVid.Prototype.OperatorScreen.Core.OperatorScreen;

namespace ShoresVid.Prototype.OperatorScreen.App;

public partial class MainWindow : Window
{
    private const double PanStep = 2.0;
    private const double TiltStep = 2.0;
    private const double ZoomStep = 0.05;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainWindowViewModel();
    }

    private OperatorScreenState Screen => ((MainWindowViewModel)DataContext!).Screen;

    private void OnCutClick(object? sender, RoutedEventArgs e) => Screen.Cut();

    private void OnReturnToNextClick(object? sender, RoutedEventArgs e) => Screen.ReturnControlsToNext();

    private void OnTileTapped(object? sender, TappedEventArgs e)
    {
        // Every tile is a Source, so the box source stages and cuts like any other. Only cameras get
        // movement controls, and the Core decides that from the type.
        if (sender is Control { DataContext: Source source })
        {
            Screen.Stage(source);
        }

        e.Handled = true;
    }

    private void OnNudgeLeftClick(object? sender, RoutedEventArgs e) => NudgeControlled(-PanStep, 0);

    private void OnNudgeRightClick(object? sender, RoutedEventArgs e) => NudgeControlled(PanStep, 0);

    private void OnNudgeUpClick(object? sender, RoutedEventArgs e) => NudgeControlled(0, TiltStep);

    private void OnNudgeDownClick(object? sender, RoutedEventArgs e) => NudgeControlled(0, -TiltStep);

    private void NudgeControlled(double panDelta, double tiltDelta)
    {
        if (Screen.ControlledCamera is { } camera)
        {
            Screen.Nudge(camera, panDelta, tiltDelta);
        }
    }

    private void OnZoomInClick(object? sender, RoutedEventArgs e) => ZoomControlled(ZoomStep);

    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => ZoomControlled(-ZoomStep);

    private void ZoomControlled(double delta)
    {
        if (Screen.ControlledCamera is { } camera)
        {
            Screen.Zoom(camera, delta);
        }
    }

    private void OnShotClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: Shot shot } && Screen.ControlledCamera is { } camera)
        {
            Screen.Recall(camera, shot);
        }
    }

    private void OnStartFollowClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: Camera camera })
        {
            Screen.StartFollow(camera);
        }
    }

    private void OnStopFollowClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: Camera camera })
        {
            Screen.StopFollow(camera);
        }
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => Screen.Confirm();

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Screen.Cancel();
}
