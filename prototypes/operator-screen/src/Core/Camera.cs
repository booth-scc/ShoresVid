namespace ShoresVid.Prototype.OperatorScreen.Core;

public enum SourceKind
{
    /// <summary>A BirdDog X4 Ultra: pan, tilt, zoom and Follow.</summary>
    Ptz,

    /// <summary>A box camera: a fixed picture with no pan, tilt, zoom or Follow.</summary>
    Box
}

public sealed record SourceDefinition(string Id, string Name, SourceKind Kind, string Mount);

public enum FollowState
{
    Off,
    Running
}

/// <summary>
/// Anything the switcher can put on Live or Next. A <see cref="Camera"/> is a PTZ head; a
/// <see cref="BoxCamera"/> is a fixed picture. The GLOSSARY is explicit that the Maki is not a
/// Camera, and the type says so: movement and Follow exist only on <see cref="Camera"/>, so the
/// screen cannot offer them for a box.
/// </summary>
public abstract class Source : ObservableObject
{
    private bool _isLive;
    private bool _isNext;
    private bool _isControlled;

    protected Source(SourceDefinition definition) => Definition = definition;

    public SourceDefinition Definition { get; }

    public string Id => Definition.Id;

    public string Name => Definition.Name;

    public string Mount => Definition.Mount;

    public SourceKind Kind => Definition.Kind;

    public abstract string KindText { get; }

    public abstract string PositionText { get; }

    public virtual bool CanMove => false;

    public virtual bool CanFollow => false;

    /// <summary>True for a box camera: shown in the tile and in the Follow panel.</summary>
    public virtual bool IsFixedSource => true;

    public virtual bool IsFollowing => false;

    public virtual bool ShowsNotFollowing => false;

    public virtual bool CanStartFollow => false;

    public virtual IReadOnlyList<Shot> Shots => [];

    /// <summary>The tile marker for the source the control panel is bound to.</summary>
    public virtual string ControlMarker => "◀ THESE CONTROLS MOVE THIS CAMERA";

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

/// <summary>A fixed box camera — the Maki. Never moves, never follows, and carries no shots.</summary>
public sealed class BoxCamera : Source
{
    public BoxCamera(SourceDefinition definition) : base(definition)
    {
    }

    public override string KindText => "Maki Ultra · fixed box";

    /// <summary>There is no position to report, so the tile says what the picture is instead.</summary>
    public override string PositionText => "Fixed wide shot · no pan, tilt or zoom";

    /// <summary>The box is staged and cut like any source, but nothing moves it.</summary>
    public override string ControlMarker => "◀ THIS SOURCE IS SELECTED — FIXED PICTURE";
}

/// <summary>One controllable PTZ Camera: its current pose, its saved shots and its Follow state.</summary>
public sealed class Camera : Source
{
    private CameraPosition _position;
    private FollowState _followState;
    private ShotSize? _followShotSize;

    public Camera(SourceDefinition definition, CameraPosition position, IEnumerable<Shot>? shots = null)
        : base(definition)
    {
        if (definition.Kind != SourceKind.Ptz)
        {
            throw new ArgumentException("A Camera must be a PTZ source.", nameof(definition));
        }

        _position = position;
        Shots = shots?.ToList() ?? [];
    }

    /// <summary>In-memory shots for this prototype; a real library would be persisted.</summary>
    public override IReadOnlyList<Shot> Shots { get; }

    public override string KindText => "BirdDog X4 Ultra · PTZ";

    public override bool CanMove => true;

    public override bool CanFollow => true;

    public override bool IsFixedSource => false;

    public override string PositionText => Position.ToString();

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

    /// <summary>
    /// The shot size a running Follow should hold after the volunteer zoomed by hand. A manual zoom
    /// keeps Follow running and retargets it; null when no shot suggests a size.
    /// </summary>
    public ShotSize? FollowShotSize
    {
        get => _followShotSize;
        internal set
        {
            if (SetField(ref _followShotSize, value))
            {
                RaisePropertyChanged(nameof(FollowShotSizeText));
            }
        }
    }

    public string FollowShotSizeText => FollowShotSize is { } size
        ? size switch
        {
            ShotSize.Close => "close",
            ShotSize.Waist => "waist",
            _ => "full",
        }
        : "unchanged";

    public override bool IsFollowing => FollowState == FollowState.Running;

    /// <summary>Follow may start only while its camera is Next or Live (ADR 0004).</summary>
    public override bool CanStartFollow => !IsFollowing && (IsLive || IsNext);

    public override bool ShowsNotFollowing => !IsFollowing;

    /// <summary>The saved shot whose zoom is closest to the camera's current zoom.</summary>
    internal Shot? NearestShot() => Shots.Count == 0
        ? null
        : Shots.MinBy(shot => Math.Abs(shot.Position.Zoom - Position.Zoom));
}
