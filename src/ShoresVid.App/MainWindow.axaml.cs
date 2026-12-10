using Avalonia.Controls;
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

    public MainWindow(OperatorScreenViewModel screen, bool kiosk, IAppLog? log)
        : this()
    {
        ArgumentNullException.ThrowIfNull(screen);

        DataContext = screen;

        // The screen is a read model over ports that change without a click: switcher truth,
        // camera links and preview frames. A timer is what makes recovery visible with no refresh
        // button. The preview receiver itself is pumped by the session on its own thread.
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _refresh.Tick += (_, _) => screen.Refresh();
        _refresh.Start();
        Closed += (_, _) => _refresh?.Stop();

        if (!kiosk)
        {
            return;
        }

        // Kiosk changes presentation only. The exit gesture is documented to the volunteer, and
        // closing this way is the same shutdown path as the window's close button.
        KioskHint.IsVisible = true;
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        WindowState = Avalonia.Controls.WindowState.FullScreen;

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

    private async void OnTiltPositiveClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.TiltPositiveAsync();
        }
    }

    private async void OnTiltNegativeClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.TiltNegativeAsync();
        }
    }

    private async void OnPanNegativeClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.PanNegativeAsync();
        }
    }

    private async void OnPanPositiveClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.PanPositiveAsync();
        }
    }

    private async void OnZoomPositiveClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.ZoomPositiveAsync();
        }
    }

    private async void OnZoomNegativeClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.ZoomNegativeAsync();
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

    private async void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (Screen is { } screen)
        {
            await screen.ConfirmAsync();
        }
    }

    private void OnConfirmCancelClick(object? sender, RoutedEventArgs e) => Screen?.Cancel();
}
