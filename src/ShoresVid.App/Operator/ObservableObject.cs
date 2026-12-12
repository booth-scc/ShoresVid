using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ShoresVid.App.Operator;

/// <summary>
/// The smallest observable base the screen needs. It lives in the App layer so the view model has
/// no Avalonia dependency and the tests can run without a renderer.
/// </summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Notify(propertyName);
        return true;
    }

    protected void Notify(string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected void NotifyAll(params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            Notify(propertyName);
        }
    }
}
