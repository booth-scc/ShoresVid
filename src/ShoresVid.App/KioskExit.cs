using Avalonia.Input;

namespace ShoresVid.App;

/// <summary>
/// Kiosk mode has no window chrome, so the volunteer needs one key combination that leaves it.
/// This is the single definition; the log line, the docs and the window handler all use it.
/// </summary>
public static class KioskExit
{
    public const string GestureText = "Ctrl+Shift+Q";

    public static bool IsExitGesture(KeyModifiers modifiers, Key key)
    {
        const KeyModifiers required = KeyModifiers.Control | KeyModifiers.Shift;
        return key == Key.Q && (modifiers & required) == required;
    }
}
