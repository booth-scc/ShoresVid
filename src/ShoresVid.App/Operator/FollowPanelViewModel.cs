using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Safety;

namespace ShoresVid.App.Operator;

/// <summary>
/// The Follow panel's whole view state: one row per source in config order, the panel's guidance
/// (including the manual two-action Handoff wording) and the plain reason Follow cannot start now.
/// It has no tuning controls and reads only the Follow runtime's snapshot; it owns no transport.
/// </summary>
public sealed class FollowPanelViewModel : ObservableObject
{
    private string _message = "";
    private string _guidanceText =
        "Follow belongs to its Camera: it starts on the Camera on Next (on Live through the " +
        "confirmation), carries on through a Cut or Fade, and stops by itself when its Camera is " +
        "no longer on Next or Live. Handoff is two deliberate actions: start Follow on the new Next, " +
        "then stop the old Camera. Nothing happens automatically.";

    public FollowPanelViewModel(IReadOnlyList<CameraConfig>? cameras = null)
    {
        Rows = (cameras ?? [])
            .Select(camera => new FollowCameraViewModel(camera))
            .ToArray();
    }

    public string Heading => "FOLLOW";

    public string GuidanceText
    {
        get => _guidanceText;
        private set => Set(ref _guidanceText, value);
    }

    /// <summary>The plain reason Follow cannot start now, or empty when the panel can offer Start.</summary>
    public string Message
    {
        get => _message;
        private set
        {
            if (Set(ref _message, value))
            {
                Notify(nameof(HasMessage));
            }
        }
    }

    public bool HasMessage => _message.Length > 0;

    public IReadOnlyList<FollowCameraViewModel> Rows { get; }

    public bool HasRows => Rows.Count > 0;

    internal void ApplyMessage(string message) => Message = message;

    internal void Apply(
        IReadOnlyDictionary<string, FollowCameraState> states,
        bool switcherUsable,
        IReadOnlyCollection<int> liveInputs,
        int? nextInput,
        bool canStartNow,
        bool hasRuntime)
    {
        foreach (var row in Rows)
        {
            var state = states.TryGetValue(row.CameraId, out var found)
                ? found
                : FollowCameraState.Off(row.CameraId);
            var isLive = switcherUsable && liveInputs.Contains(row.Camera.SwitcherInput);
            var isNext = switcherUsable && nextInput is { } next && row.Camera.SwitcherInput == next;
            row.Apply(isNext, isLive, state, canStartNow: canStartNow, hasRuntime: hasRuntime);
        }
    }
}

/// <summary>One Camera row in the Follow panel: state, plain reason, estimated label and Start/Stop.</summary>
public sealed class FollowCameraViewModel : ObservableObject
{
    private bool _isNext;
    private bool _isLive;
    private bool _isFollowing;
    private bool _isLost;
    private bool _showsStart;
    private bool _showsStop;
    private string _badgeText = "";
    private bool _hasBadge;
    private string _statusText = "not following";
    private string _estimatedText = "";
    private bool _showEstimated;
    private string _shotSizeText = "";

    public FollowCameraViewModel(CameraConfig camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        Camera = camera;
        CameraId = camera.Id;
        Name = camera.Name;
        IsFixed = camera.Kind == CameraKind.Fixed;
        if (IsFixed)
        {
            _statusText = "fixed source — never follows";
        }
    }

    public CameraConfig Camera { get; }

    public string CameraId { get; }

    public string Name { get; }

    public bool IsFixed { get; }

    public bool IsNext
    {
        get => _isNext;
        private set
        {
            if (Set(ref _isNext, value))
            {
                Notify(nameof(RoleText));
            }
        }
    }

    public bool IsLive
    {
        get => _isLive;
        private set
        {
            if (Set(ref _isLive, value))
            {
                Notify(nameof(RoleText));
            }
        }
    }

    public string RoleText => IsFixed
        ? "fixed source"
        : IsNext && IsLive
            ? "NEXT · LIVE"
            : IsNext
                ? "NEXT"
                : IsLive
                    ? "LIVE"
                    : "";

    public bool IsFollowing
    {
        get => _isFollowing;
        private set => Set(ref _isFollowing, value);
    }

    public bool IsLost
    {
        get => _isLost;
        private set => Set(ref _isLost, value);
    }

    /// <summary>Start is offered only on the Camera on Next, and never on a fixed source.</summary>
    public bool ShowsStart
    {
        get => _showsStart;
        private set => Set(ref _showsStart, value);
    }

    /// <summary>Stop is offered for every following Camera, including Live-not-Next, with no confirmation.</summary>
    public bool ShowsStop
    {
        get => _showsStop;
        private set => Set(ref _showsStop, value);
    }

    public string BadgeText
    {
        get => _badgeText;
        private set => Set(ref _badgeText, value);
    }

    public bool HasBadge
    {
        get => _hasBadge;
        private set => Set(ref _hasBadge, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    public string EstimatedText
    {
        get => _estimatedText;
        private set => Set(ref _estimatedText, value);
    }

    public bool ShowEstimated
    {
        get => _showEstimated;
        private set => Set(ref _showEstimated, value);
    }

    public string ShotSizeText
    {
        get => _shotSizeText;
        private set => Set(ref _shotSizeText, value);
    }

    internal void Apply(
        bool isNext,
        bool isLive,
        FollowCameraState state,
        bool canStartNow,
        bool hasRuntime)
    {
        IsNext = isNext;
        IsLive = isLive;

        if (IsFixed)
        {
            IsFollowing = false;
            IsLost = false;
            ShowsStart = false;
            ShowsStop = false;
            BadgeText = "";
            HasBadge = false;
            StatusText = "fixed source — never follows";
            EstimatedText = "";
            ShowEstimated = false;
            ShotSizeText = "";
            return;
        }

        IsFollowing = state.IsFollowing;
        IsLost = state.State == FollowState.Lost;
        ShowsStart = canStartNow && isNext && !IsFollowing;
        ShowsStop = hasRuntime && IsFollowing;
        BadgeText = FollowDisplay.Badge(state);
        HasBadge = FollowDisplay.HasBadge(state);
        EstimatedText = state.Estimated ? "Estimated geometry" : "";
        ShowEstimated = state.Estimated;
        ShotSizeText = state.IsFollowing && state.ShotSize is { } size
            ? $"Shot size: {FollowDisplay.ShotSizeKey(size)}"
            : "";
        StatusText = FollowDisplay.PanelStatus(state, isNext, isLive);
    }
}

/// <summary>
/// Shared wording for the panel and the tile so both label the same state the same way. It never
/// calls estimated geometry measured or calibrated.
/// </summary>
internal static class FollowDisplay
{
    public static string ShotSizeKey(ShotSize size) => size switch
    {
        ShotSize.Full => "full",
        ShotSize.Waist => "waist",
        ShotSize.Close => "close",
        _ => size.ToString().ToLowerInvariant(),
    };

    public static string Badge(FollowCameraState state) => state.State switch
    {
        FollowState.Following => "FOLLOWING",
        FollowState.Lost => "LOST",
        _ => "",
    };

    public static bool HasBadge(FollowCameraState state) =>
        state.State is FollowState.Following or FollowState.Lost;

    public static string PanelStatus(FollowCameraState state, bool isNext, bool isLive)
    {
        var estimated = state.Estimated ? " · estimated geometry" : "";
        var shot = state.ShotSize is { } size ? $" — {ShotSizeKey(size)} shot size" : "";

        return state.State switch
        {
            FollowState.Following => $"Following{shot}{estimated}",
            FollowState.Lost =>
                $"Lost — holding the shot and waiting{estimated}" +
                (string.IsNullOrWhiteSpace(state.Reason) ? "" : $" — {state.Reason}"),
            FollowState.Stopped =>
                $"Follow stopped: {DescribeStop(state.StopCause, state.Reason)}{estimated}",
            FollowState.Unavailable =>
                (string.IsNullOrWhiteSpace(state.Reason) ? "Follow cannot start." : state.Reason) + estimated,
            _ => isNext || isLive
                ? "not following"
                : "not following — Follow runs only while its Camera is on Next or Live",
        };
    }

    public static string TileText(FollowCameraState state)
    {
        var estimated = state.Estimated ? " · estimated geometry" : "";
        var shot = state.ShotSize is { } size ? $" · {ShotSizeKey(size)} shot" : "";

        return state.State switch
        {
            FollowState.Following => $"Following{shot}{estimated}",
            FollowState.Lost =>
                $"Lost — holding the shot{estimated}" +
                (string.IsNullOrWhiteSpace(state.Reason) ? "" : $": {state.Reason}"),
            FollowState.Stopped =>
                $"Follow stopped: {DescribeStop(state.StopCause, state.Reason)}{estimated}",
            FollowState.Unavailable =>
                (string.IsNullOrWhiteSpace(state.Reason)
                    ? "Follow unavailable"
                    : $"Follow unavailable — {state.Reason}") + estimated,
            _ => "",
        };
    }

    public static string DescribeStop(SafetyStopCause? cause, string? reason)
    {
        if (!string.IsNullOrWhiteSpace(reason))
        {
            return reason;
        }

        return cause switch
        {
            SafetyStopCause.Quit => "ShoresVid is closing",
            SafetyStopCause.NextChanged => "the switcher moved Next to another camera",
            SafetyStopCause.WentLive => "the camera went Live",
            SafetyStopCause.LeaseLost => "the control stopped renewing",
            SafetyStopCause.Released => "the control was released",
            SafetyStopCause.Offline => "the camera went offline",
            SafetyStopCause.VolunteerStop => "the volunteer stopped Follow",
            SafetyStopCause.LeftNextOrLive => "the camera is no longer on Next or Live",
            SafetyStopCause.SwitcherUnknown => "the switcher state is unknown",
            SafetyStopCause.PerceptionFault => "perception faulted while following",
            _ => "Follow ended",
        };
    }
}
