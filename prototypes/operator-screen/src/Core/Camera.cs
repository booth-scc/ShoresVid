namespace ShoresVid.Prototype.OperatorScreen.Core;

public enum CameraKind
{
    /// <summary>A BirdDog X4 Ultra: pan, tilt, zoom and Follow.</summary>
    Ptz,

    /// <summary>The Maki Ultra: a fixed box camera. Never moves, never follows.</summary>
    Fixed
}

public sealed record CameraDefinition(string Id, string Name, CameraKind Kind, string Mount);

public enum FollowState
{
    Off,
    Running
}

public sealed class Camera : ObservableObject
{
    private CameraPosition _position;
    private FollowState _followState;
    private bool _isLive;
    private bool _isNext;
    private bool _isControlled;

    public Camera(CameraDefinition definition, CameraPosition position, IEnumerable<Shot>? shots = null)
    {
        Definition = definition;
        _position = position;
        Shots = shots?.ToList() ?? new List<Shot>();
    }

    public CameraDefinition Definition { get; }

    /// <summary>In-memory shots for this prototype; a real library would be persisted.</summary>
    public IReadOnlyList<Shot> Shots { get; }

    public string Id => Definition.Id;

    public string Name => Definition.Name;

    public string Mount => Definition.Mount;

    public CameraKind Kind => Definition.Kind;

    public bool CanMove => Kind == CameraKind.Ptz;

    public bool CanFollow => Kind == CameraKind.Ptz;

    public bool IsFixedCamera => !CanFollow;

    public string KindText => Kind == CameraKind.Ptz ? "BirdDog X4 Ultra · PTZ" : "Maki Ultra · fixed wide";

    public CameraPosition Position
    {
        get => _position;
        internal set
        {
            if (SetField(ref _position, value))
            {
                RaisePropertyChanged(nameof(PositionText));
            }
        }
    }

    public string PositionText => Position.ToString();

    public FollowState FollowState
    {
        get => _followState;
        internal set
        {
            if (SetField(ref _followState, value))
            {
                RaisePropertyChanged(nameof(IsFollowing));
                RaisePropertyChanged(nameof(CanStartFollow));
                RaisePropertyChanged(nameof(ShowsNotFollowing));
            }
        }
    }

    public bool IsFollowing => FollowState == FollowState.Running;

    /// <summary>Follow may start only while its camera is Next or Live (ADR 0004).</summary>
    public bool CanStartFollow => CanFollow && !IsFollowing && (IsLive || IsNext);

    public bool ShowsNotFollowing => CanFollow && !IsFollowing;

    public bool IsLive
    {
        get => _isLive;
        internal set
        {
            if (SetField(ref _isLive, value))
            {
                RaisePropertyChanged(nameof(CanStartFollow));
            }
        }
    }

    public bool IsNext
    {
        get => _isNext;
        internal set
        {
            if (SetField(ref _isNext, value))
            {
                RaisePropertyChanged(nameof(CanStartFollow));
            }
        }
    }

    public bool IsControlled
    {
        get => _isControlled;
        internal set => SetField(ref _isControlled, value);
    }
}
