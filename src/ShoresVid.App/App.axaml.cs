using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Shell;

namespace ShoresVid.App;

public partial class App : Application
{
    private readonly ShellModel? _shell;
    private readonly bool _kiosk;
    private readonly IAppLog? _log;

    public App()
    {
    }

    public App(ShellModel shell, bool kiosk, IAppLog? log)
    {
        _shell = shell;
        _kiosk = kiosk;
        _log = log;
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _shell is null
                ? new MainWindow()
                : new MainWindow(_shell, _kiosk, _log);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
