using Avalonia.Controls;
using ShoresVid.Core.Shell;

namespace ShoresVid.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(ShellModel shell)
        : this()
    {
        DataContext = shell;
    }
}
