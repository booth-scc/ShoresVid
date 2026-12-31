using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;

namespace ShoresVid.App.Operator;

/// <summary>
/// One source tile. The tiles are sources, not four Cameras: the Maki is fixed and the model says
/// so, so nothing in the view can offer it movement or shots.
/// </summary>
public sealed class SourceTileViewModel : ObservableObject
{
    // The config schema has no mount field, and this ticket does not change the schema. These
    // labels come from calibration/cameras.json's per-camera notes (the deployment record) and
    // are static for the booth; unknown ids fall back to the model name alone.
    private static readonly Dictionary<string, string> Mounts = new(StringComparer.Ordinal)
    {
        ["cam-1"] = "back left, seen from the booth",
        ["cam-2s"] = "back wall, centre",
        ["cam-3"] = "high on the back wall, above the Maki",
        ["cam-4"] = "near the stage, far right",
    };

    private bool _isLive;
    private bool _isNext;
    private bool _isControlled;
    private bool _isOffline;
    private bool _isConnecting;
    private string _statusText = "control link not reported";
    private string _positionText = "position not reported";
    private string _previewStatusText = "";
    private bool _isFollowing;
    private bool _isLost;
    private string _followBadgeText = "";
    private string _followText = "";

    public SourceTileViewModel(CameraConfig camera)
    {
        Camera = camera ?? throw new ArgumentNullException(nameof(camera));
        Id = camera.Id;
        Name = camera.Name;
        IsFixed = camera.Kind == CameraKind.Fixed;
        KindText = IsFixed ? "fixed source" : "Camera";
        MountText = Mounts.TryGetValue(camera.Id, out var mount)
            ? $"{camera.Model} · {mount}"
            : camera.Model;
        InputText = $"switcher input {camera.SwitcherInput}";
        NdiName = camera.NdiName;
    }

    public CameraConfig Camera { get; }

    public string Id { get; }

    public string Name { get; }

    public string MountText { get; }

    public string KindText { get; }

    public string InputText { get; }

    public string NdiName { get; }

    public bool IsFixed { get; }

    /// <summary>The tile marker for the source the controls are bound to.</summary>
    public string ControlMarker => IsFixed
        ? "NO CONTROLS — FIXED PICTURE"
        : "THESE CONTROLS MOVE THIS CAMERA";

    public bool IsLive
    {
        get => _isLive;
        private set => Set(ref _isLive, value);
    }

    public bool IsNext
    {
        get => _isNext;
        private set => Set(ref _isNext, value);
    }

    public bool IsControlled
    {
        get => _isControlled;
        private set => Set(ref _isControlled, value);
    }

    public bool IsOffline
    {
        get => _isOffline;
        private set => Set(ref _isOffline, value);
    }

    public bool IsConnecting
    {
        get => _isConnecting;
        private set => Set(ref _isConnecting, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    public string PositionText
    {
        get => _positionText;
        private set => Set(ref _positionText, value);
    }

    public string PreviewStatusText
    {
        get => _previewStatusText;
        private set => Set(ref _previewStatusText, value);
    }

    /// <summary>True while this Camera is following, including the Lost hold state.</summary>
    public bool IsFollowing
    {
        get => _isFollowing;
        private set
        {
            if (Set(ref _isFollowing, value))
            {
                Notify(nameof(HasFollowBadge));
            }
        }
    }

    public bool IsLost
    {
        get => _isLost;
        private set => Set(ref _isLost, value);
    }

    public string FollowBadgeText
    {
        get => _followBadgeText;
        private set => Set(ref _followBadgeText, value);
    }

    public bool HasFollowBadge => _isFollowing;

    /// <summary>Plain Follow state for the tile: Following, Lost, estimated, stopped or why it is unavailable.</summary>
    public string FollowText
    {
        get => _followText;
        private set
        {
            if (Set(ref _followText, value))
            {
                Notify(nameof(HasFollowText));
            }
        }
    }

    public bool HasFollowText => _followText.Length > 0;

    public PictureViewModel Picture { get; } = new();

    internal void Apply(
        bool isLive,
        bool isNext,
        bool isControlled,
        bool isOffline,
        bool isConnecting,
        string statusText,
        string positionText,
        string previewStatusText)
    {
        IsLive = isLive;
        IsNext = isNext;
        IsControlled = isControlled;
        IsOffline = isOffline;
        IsConnecting = isConnecting;
        StatusText = statusText;
        PositionText = positionText;
        PreviewStatusText = previewStatusText;
    }

    internal void ApplyFollow(FollowCameraState state)
    {
        if (IsFixed)
        {
            IsFollowing = false;
            IsLost = false;
            FollowBadgeText = "";
            FollowText = "fixed source — never follows";
            return;
        }

        IsFollowing = state.IsFollowing;
        IsLost = state.State == FollowState.Lost;
        FollowBadgeText = FollowDisplay.Badge(state);
        FollowText = FollowDisplay.TileText(state);
    }
}
