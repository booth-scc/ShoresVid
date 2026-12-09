using OperatorScreenState = ShoresVid.Prototype.OperatorScreen.Core.OperatorScreen;

namespace ShoresVid.Prototype.OperatorScreen.App;

/// <summary>Thin wrapper so the window can bind to the Core state without any UI logic leaking into Core.</summary>
public sealed class MainWindowViewModel
{
    public OperatorScreenState Screen { get; } = OperatorScreenState.CreateDefault();
}
