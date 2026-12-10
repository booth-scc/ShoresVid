using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ShoresVid.App.Operator;
using ShoresVid.Core.Logging;

namespace ShoresVid.App;

public partial class App : Application
{
    private readonly OperatorScreenViewModel? _screen;
    private readonly bool _kiosk;
    private readonly IAppLog? _log;

    public App()
    {
    }

    public App(OperatorScreenViewModel screen, bool kiosk, IAppLog? log)
    {
        _screen = screen;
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
            desktop.MainWindow = _screen is null
                ? new MainWindow()
                : new MainWindow(_screen, _kiosk, _log);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
