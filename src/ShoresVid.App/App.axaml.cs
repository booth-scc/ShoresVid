using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ShoresVid.Core.Shell;

namespace ShoresVid.App;

public partial class App : Application
{
    private readonly ShellModel? _shell;

    public App()
    {
    }

    public App(ShellModel shell)
    {
        _shell = shell;
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _shell is null ? new MainWindow() : new MainWindow(_shell);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
