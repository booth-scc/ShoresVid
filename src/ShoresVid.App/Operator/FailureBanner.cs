namespace ShoresVid.App.Operator;

/// <summary>
/// Failures in the order the screen must prefer them. A lower value wins: a config error hides a
/// switcher problem, and a switcher problem hides a camera tile's state. Only one banner is
/// shown; everything else stays on its tile.
/// </summary>
public enum FailureKind
{
    None = 0,
    ConfigError = 1,
    SwitcherUnknown = 2,
    SwitcherTransition = 3,
    CameraOffline = 4,
    PreviewMissing = 5,
}

/// <summary>The one primary banner, its cause, and what the volunteer can do next.</summary>
public sealed record FailureBanner(
    FailureKind Kind,
    string Headline,
    string Detail,
    string Action,
    bool IsWarning = false)
{
    public bool IsError => !IsWarning;
}
