using Avalonia.Controls;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Shell;

namespace ShoresVid.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(ShellModel shell, bool kiosk, IAppLog? log)
        : this()
    {
        DataContext = shell;

        if (!kiosk)
        {
            return;
        }

        // Kiosk changes presentation only. The exit gesture is documented to the volunteer, and
        // closing this way is the same shutdown path as the window's close button.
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
}
