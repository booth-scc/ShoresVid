using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ShoresVid.App.Operator;
using ShoresVid.Core.Logging;

namespace ShoresVid.App;

public partial class MainWindow : Window
{
    private DispatcherTimer? _refresh;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(OperatorScreenViewModel screen, bool kiosk, int? monitor, IAppLog? log)
        : this()
    {
        ArgumentNullException.ThrowIfNull(screen);

        DataContext = screen;

        // The screen is a read model over ports that change without a click: switcher truth,
        // camera links and preview frames. A timer is what makes recovery visible with no refresh
        // button. The preview receiver itself is pumped by the session on its own thread.
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _refresh.Tick += async (_, _) =>
        {
            await screen.PumpHoldAsync();
            screen.Refresh();
        };
        _refresh.Start();
        Closed += (_, _) => _refresh?.Stop();

        if (kiosk || monitor is not null)
        {
            Opened += (_, _) => PlaceWindow(kiosk, monitor, log);
        }

        if (!kiosk)
        {
            return;
        }

        // Kiosk changes presentation only. The exit gesture is documented to the volunteer, and
        // closing this way is the same shutdown path as the window's close button.
        KioskHint.IsVisible = true;
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;

        KeyDown += (_, eventArgs) =>
        {
            if (!KioskExit.IsExitGesture(eventArgs.KeyModifiers, eventArgs.Key))
            {
                return;
            }

            eventArgs.Handled = true;
            log?.Information(
                "kiosk.exit",
                "Kiosk exit gesture; closing ShoresVid",
                ("exit-gesture", KioskExit.GestureText));
            Close();
        };
    }

    private OperatorScreenViewModel? Screen => DataContext as OperatorScreenViewModel;

    private void PlaceWindow(bool kiosk, int? monitor, IAppLog? log)
    {
        if (monitor is { } requested)
        {
            var screens = Screens.All;
            if (!MonitorSelection.TryResolve(requested, screens.Count, out var index, out var error))
            {
                log?.Error(
                    "kiosk.monitor.invalid",
                    error,
                    ("monitor", requested),
                    ("monitors", screens.Count));

                // Ask the lifetime to stop with the documented code; do not Close() first, because
                // the desktop lifetime would then take its default 0 and lose the failure.
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                {
                    AppShutdown.RequestInvalidMonitor(desktop.Shutdown);
                }

                return;
            }

            var target = screens[index];
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = target.Bounds.Position;
            log?.Information(
                "kiosk.monitor",
                "Opening on the requested monitor",
                ("monitor", requested),
                ("bounds", target.Bounds.ToString()));
        }

        if (kiosk)
        {
            WindowState = WindowState.FullScreen;
        }
    }

    private void OnTiltPositivePressed(object? sender, PointerPressedEventArgs e) =>
        BeginHold(sender, e, screen => screen.BeginTiltPositiveHoldAsync());

    private void OnTiltNegativePressed(object? sender, PointerPressedEventArgs e) =>
        BeginHold(sender, e, screen => screen.BeginTiltNegativeHoldAsync());

    private void OnPanNegativePressed(object? sender, PointerPressedEventArgs e) =>
        BeginHold(sender, e, screen => screen.BeginPanNegativeHoldAsync());

    private void OnPanPositivePressed(object? sender, PointerPressedEventArgs e) =>
        BeginHold(sender, e, screen => screen.BeginPanPositiveHoldAsync());

    private void OnZoomPositivePressed(object? sender, PointerPressedEventArgs e) =>
        BeginHold(sender, e, screen => screen.BeginZoomPositiveHoldAsync());

    private void OnZoomNegativePressed(object? sender, PointerPressedEventArgs e) =>
        BeginHold(sender, e, screen => screen.BeginZoomNegativeHoldAsync());

    private void BeginHold(
        object? sender,
        PointerPressedEventArgs e,
        Func<OperatorScreenViewModel, Task> begin)
    {
        if (sender is not Control control ||
            !e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Capture so a pointer-up outside the button still releases the held move.
        e.Pointer.Capture(control);

        if (Screen is { } screen)
        {
            _ = begin(screen);
        }
    }

    private async void OnHoldReleased(object? sender, PointerReleasedEventArgs e)
    {
        e.Pointer.Capture(null);
        if (Screen is { } screen)
        {
            await screen.EndHoldAsync();
        }
    }

    private async void OnHoldCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.EndHoldAsync();
        }
    }

    private async void OnShotClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen &&
            sender is Button { DataContext: ShotViewModel shot })
        {
            await screen.RecallAsync(shot.Id);
        }
    }

    private async void OnSaveShotClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.SaveShotAsync();
        }
    }

    private async void OnStartFollowClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.StartFollowAsync();
        }
    }

    private async void OnStopFollowClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen &&
            sender is Button { DataContext: FollowCameraViewModel row })
        {
            await screen.StopFollowAsync(row.CameraId);
        }
    }

    private async void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.ConfirmAsync();
        }
    }

    private void OnConfirmCancelClick(object? sender, RoutedEventArgs e) => Screen?.Cancel();
}
