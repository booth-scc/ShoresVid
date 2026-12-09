namespace ShoresVid.Prototype.OperatorScreen.Core;

/// <summary>
/// The operator screen's behaviour, with no Avalonia in sight so it can be tested headlessly.
/// The Actuation guard lives here: every operator-commanded move passes through <see cref="Execute"/>.
///
/// Follow has an interlock of its own, from the operating model (ADR 0004): a manual pan/tilt nudge or
/// a shot recall on a following Camera <em>ends</em> its Follow, while a manual zoom keeps it running
/// and retargets the shot size. Follow's own steering is exempt from the Actuation guard.
/// </summary>
public sealed class OperatorScreen : ObservableObject
{
    private readonly List<Source> _sources;
    private Source _live;
    private Source _next;
    private Source _controlled;
    private bool _controlsMoveLiveCamera;
    private ActuationPrompt? _pendingPrompt;
    private Action? _pendingApply;
    private string _notice = string.Empty;
    private string _interlockNotice = string.Empty;

    private OperatorScreen(IEnumerable<Source> sources, string liveCameraId, string nextCameraId)
    {
        _sources = sources.ToList();
        if (_sources.Select(source => source.Id).Distinct().Count() != _sources.Count)
        {
            throw new ArgumentException("Source ids must be unique.", nameof(sources));
        }

        _live = Source(liveCameraId);
        _next = Source(nextCameraId);
        _controlled = _next;
        RefreshCameraFlags();
    }

    public static OperatorScreen CreateDefault()
    {
        var sources = new Source[]
        {
            new Camera(
                new SourceDefinition("Cam-1", "Cam-1", SourceKind.Ptz, "X4 Ultra · back left"),
                CameraPosition.Neutral,
                SeedShots(panOffset: 0)),
            new BoxCamera(new SourceDefinition("Cam-2S", "Cam-2S Maki", SourceKind.Box, "Maki Ultra · back wall, centre")),
            new Camera(
                new SourceDefinition("Cam-3", "Cam-3", SourceKind.Ptz, "X4 Ultra · back wall, above Maki"),
                CameraPosition.Neutral,
                SeedShots(panOffset: 4)),
            new Camera(
                new SourceDefinition("Cam-4", "Cam-4", SourceKind.Ptz, "X4 Ultra · stage right"),
                CameraPosition.Neutral,
                SeedShots(panOffset: -4))
        };

        return new OperatorScreen(sources, liveCameraId: "Cam-1", nextCameraId: "Cam-3");
    }

    private static IReadOnlyList<Shot> SeedShots(double panOffset) => new[]
    {
        new Shot("Wide", ShotSize.Full, new CameraPosition(panOffset, 0, 0)),
        new Shot("Waist – centre", ShotSize.Waist, new CameraPosition(panOffset, 5, 0.45)),
        new Shot("Close – lectern", ShotSize.Close, new CameraPosition(panOffset + 8, 5, 0.8))
    };

    /// <summary>Every tile, in screen order: the PTZ Cameras and the fixed box source.</summary>
    public IReadOnlyList<Source> Sources => _sources;

    public Source Live => _live;

    public Source Next => _next;

    /// <summary>The source the control panel is bound to. Normally the Camera on Next.</summary>
    public Source Controlled => _controlled;

    /// <summary>The controlled source as a PTZ Camera, or null when it is a box camera.</summary>
    public Camera? ControlledCamera => _controlled as Camera;

    /// <summary>Shots for the control panel; empty for a box camera.</summary>
    public IReadOnlyList<Shot> ControlledShots => _controlled.Shots;

    /// <summary>True once the volunteer has confirmed a move on the Camera on Live.</summary>
    public bool ControlsMoveLiveCamera
    {
        get => _controlsMoveLiveCamera;
        private set
        {
            if (SetField(ref _controlsMoveLiveCamera, value))
            {
                RaisePropertyChanged(nameof(ControlHeading));
            }
        }
    }

    public ActuationPrompt? PendingPrompt
    {
        get => _pendingPrompt;
        private set
        {
            if (SetField(ref _pendingPrompt, value))
            {
                RaisePropertyChanged(nameof(HasPendingPrompt));
            }
        }
    }

    public bool HasPendingPrompt => PendingPrompt is not null;

    public string Notice
    {
        get => _notice;
        private set => SetField(ref _notice, value);
    }

    public string ControlHeading => _controlled is Camera
        ? ControlsMoveLiveCamera
            ? $"These controls move {Controlled.Name} · LIVE"
            : $"These controls move {Controlled.Name} · NEXT"
        : $"{Controlled.Name} is a fixed box camera · " + (ControlsMoveLiveCamera ? "LIVE" : "NEXT");

    /// <summary>View-facing: a box camera has no movement controls, so the panel explains instead.</summary>
    public bool ControlledIsFixed => _controlled is not ShoresVid.Prototype.OperatorScreen.Core.Camera;

    /// <summary>View-facing positive twin of <see cref="ControlledIsFixed"/>.</summary>
    public bool ControlledCanMove => _controlled is ShoresVid.Prototype.OperatorScreen.Core.Camera;

    public Source Source(string id) =>
        _sources.SingleOrDefault(source => source.Id == id)
        ?? throw new ArgumentException($"No source with id '{id}'.", nameof(id));

    /// <summary>The named source as a PTZ Camera; throws when it is a box.</summary>
    public Camera Camera(string id) =>
        Source(id) as Camera
        ?? throw new ArgumentException($"Source '{id}' is a fixed box camera, not a Camera.", nameof(id));

    /// <summary>The named source as a fixed box camera; throws when it is a PTZ head.</summary>
    public BoxCamera Box(string id) =>
        Source(id) as BoxCamera
        ?? throw new ArgumentException($"Source '{id}' is a Camera, not a box.", nameof(id));

    /// <summary>
    /// A tile was clicked. A source that is not on Live becomes the source on Next; the tile that is
    /// on Live may only be taken over through the Actuation guard's second confirmation.
    /// </summary>
    public CommandOutcome Stage(Source source)
    {
        if (source == _live)
        {
            if (source is not Camera camera)
            {
                Notice = $"{source.Name} is on Live, but it is a fixed box camera — there is nothing to move.";
                return CommandOutcome.Blocked;
            }

            var actionText = ControlsMoveLiveCamera
                ? $"keep moving {camera.Name}, the camera on Live"
                : $"take the controls of {camera.Name}, the camera on Live";
            PendingPrompt = BuildPrompt(
                camera,
                actionText,
                "Confirming takes the controls. Nothing moves until you press a control, and then the " +
                "Live picture will move.");
            _pendingApply = () =>
            {
                ControlsMoveLiveCamera = true;
                SetControlled(camera);
            };
            Notice = $"Waiting for confirmation before the controls move {camera.Name} on Live.";
            return CommandOutcome.NeedsConfirmation;
        }

        if (source == _next)
        {
            ReturnControlsToNext();
            Notice = $"Controls are already on {source.Name} · NEXT.";
            return CommandOutcome.Done;
        }

        _next = source;
        RaisePropertyChanged(nameof(Next));
        ControlsMoveLiveCamera = false;
        SetControlled(source);
        RefreshCameraFlags();
        StopFollowsLeftBehind();
        Notice = $"{source.Name} is now on Next. The next Cut puts it on Live.";
        return CommandOutcome.Done;
    }

    /// <summary>Cut: Live becomes whatever was staged on Next.</summary>
    public void Cut()
    {
        _live = _next;
        RaisePropertyChanged(nameof(Live));
        ControlsMoveLiveCamera = false;
        SetControlled(_next);
        RefreshCameraFlags();
        StopFollowsLeftBehind();
        Notice = $"Cut. {_live.Name} is now on Live.";
    }

    /// <summary>Puts the controls back on the Camera on Next, disarming any Live-camera takeover.</summary>
    public void ReturnControlsToNext()
    {
        ControlsMoveLiveCamera = false;
        SetControlled(_next);
        RefreshCameraFlags();
    }

    /// <summary>Accepts the pending second confirmation and applies exactly the move it named.</summary>
    public CommandOutcome Confirm()
    {
        if (_pendingApply is null || PendingPrompt is null)
        {
            Notice = "Nothing is waiting for confirmation.";
            return CommandOutcome.Blocked;
        }

        var actionText = PendingPrompt.ActionText;
        var apply = _pendingApply;
        _pendingApply = null;
        PendingPrompt = null;
        apply();
        AppendNotice($"Confirmed — {actionText}.");
        return CommandOutcome.Done;
    }

    /// <summary>Declines the pending confirmation. Nothing is applied, nothing is armed.</summary>
    public void Cancel()
    {
        if (PendingPrompt is null)
        {
            return;
        }

        var cameraName = PendingPrompt.CameraName;
        _pendingApply = null;
        PendingPrompt = null;
        _interlockNotice = string.Empty;
        Notice = $"Cancelled — {cameraName} was not moved.";
    }

    /// <summary>A manual pan/tilt nudge. On a following Camera it ends Follow (ADR 0004).</summary>
    public CommandOutcome Nudge(Camera camera, double panDelta, double tiltDelta)
    {
        var action = DescribeNudge(camera, panDelta, tiltDelta);
        return Execute(camera, action, () =>
        {
            camera.Position = camera.Position.Nudged(panDelta, tiltDelta);
            if (panDelta != 0 || tiltDelta != 0)
            {
                EndFollowForManualMove(camera);
            }
        }, consequence: ManualMoveConsequence(camera));
    }

    /// <summary>
    /// A manual zoom. On a following Camera Follow keeps running and retargets the shot size, because
    /// the volunteer is choosing a new size for Follow to hold, not taking the camera over.
    /// </summary>
    public CommandOutcome Zoom(Camera camera, double delta)
    {
        var before = camera.Position;
        var after = before.Zoomed(delta);
        var action =
            $"zoom {camera.Name} {(delta >= 0 ? "in" : "out")} ({before.ZoomPercent:0} % → {after.ZoomPercent:0} %)";
        return Execute(camera, action, () =>
        {
            camera.Position = after;
            if (camera.IsFollowing)
            {
                var nearest = camera.NearestShot();
                if (nearest is not null)
                {
                    camera.FollowShotSize = nearest.Size;
                }

                _interlockNotice =
                    $" Follow is still running on {camera.Name} and will now hold the " +
                    $"{camera.FollowShotSizeText} shot.";
            }
        }, consequence: camera.IsFollowing
            ? "The camera is following, so confirming keeps its Follow running and retargets the shot size."
            : null);
    }

    /// <summary>A shot recall. On a following Camera it ends Follow (ADR 0004).</summary>
    public CommandOutcome Recall(Camera camera, Shot shot)
    {
        if (!camera.Shots.Contains(shot))
        {
            Notice = $"That shot does not belong to {camera.Name}.";
            return CommandOutcome.Blocked;
        }

        var action = $"recall the shot “{shot.Name}” on {camera.Name} ({shot.SizeText} shot)";
        return Execute(camera, action, () =>
        {
            camera.Position = shot.Position;
            EndFollowForManualMove(camera);
        }, consequence: ManualMoveConsequence(camera));
    }

    /// <summary>The sentence a Live-camera guard prompt needs when Follow is running on it.</summary>
    private static string? ManualMoveConsequence(Camera camera) => camera.IsFollowing
        ? "The camera is following, so confirming also ends its Follow."
        : null;

    /// <summary>
    /// Follow belongs to its camera: it starts on Next (or on Live through the guard) and then keeps
    /// running while that camera is Next or Live, through a Cut to it and while another source is
    /// staged.
    /// </summary>
    public CommandOutcome StartFollow(Camera camera)
    {
        if (camera != _next && camera != _live)
        {
            Notice = $"{camera.Name} is neither on Next nor on Live. Follow runs only while its camera is Next or Live.";
            return CommandOutcome.Blocked;
        }

        if (camera.IsFollowing)
        {
            Notice = $"{camera.Name} is already following.";
            return CommandOutcome.Done;
        }

        var actionText = $"start Follow on {camera.Name}";
        return Execute(
            camera,
            actionText,
            () => camera.FollowState = FollowState.Running,
            armsLiveControl: false,
            consequence:
                "Follow will steer it continuously while it is on Next or Live, and will carry on when " +
                "it goes Live, until you stop it or move it by hand.");
    }

    /// <summary>
    /// Follow steering is not an operator-commanded move: it is exempt from the Actuation guard.
    /// A Follow deliberately started on a camera carries on when that camera goes Live.
    /// </summary>
    public CommandOutcome SteerFollow(Camera camera, double panDelta, double tiltDelta)
    {
        if (!camera.IsFollowing)
        {
            Notice = $"{camera.Name} is not following.";
            return CommandOutcome.Blocked;
        }

        camera.Position = camera.Position.Nudged(panDelta, tiltDelta);
        return CommandOutcome.Done;
    }

    /// <summary>Stopping is always allowed: it only ever reduces camera motion.</summary>
    public void StopFollow(Camera camera)
    {
        if (!camera.IsFollowing)
        {
            return;
        }

        camera.FollowState = FollowState.Off;
        Notice = $"{camera.Name} stopped following.";
    }

    private static string DescribeNudge(Camera camera, double panDelta, double tiltDelta)
    {
        var parts = new List<string>();
        if (panDelta != 0)
        {
            parts.Add($"pan {camera.Name} {(panDelta > 0 ? "right" : "left")} by {Math.Abs(panDelta):0.0}°");
        }

        if (tiltDelta != 0)
        {
            parts.Add($"tilt {camera.Name} {(tiltDelta > 0 ? "up" : "down")} by {Math.Abs(tiltDelta):0.0}°");
        }

        return parts.Count == 0 ? $"move {camera.Name}" : string.Join(" and ", parts);
    }

    /// <summary>The interlock from the operating model: a manual pan/tilt or recall ends Follow.</summary>
    private void EndFollowForManualMove(Camera camera)
    {
        if (!camera.IsFollowing)
        {
            return;
        }

        camera.FollowState = FollowState.Off;
        camera.FollowShotSize = null;
        _interlockNotice =
            $" {camera.Name} stopped following: a manual pan, tilt or shot ends Follow.";
    }

    private CommandOutcome Execute(
        Camera camera,
        string actionText,
        Action apply,
        bool armsLiveControl = true,
        string? consequence = null)
    {
        _interlockNotice = string.Empty;

        if (camera != _next && camera != _live)
        {
            Notice = $"{camera.Name} is neither on Next nor on Live, so its controls are idle.";
            return CommandOutcome.Blocked;
        }

        if (camera == _live && !ControlsMoveLiveCamera)
        {
            PendingPrompt = BuildPrompt(camera, actionText, consequence);
            _pendingApply = () =>
            {
                if (armsLiveControl)
                {
                    ControlsMoveLiveCamera = true;
                    SetControlled(camera);
                }

                apply();
            };
            Notice = $"Waiting for confirmation before moving {camera.Name} on Live.";
            return CommandOutcome.NeedsConfirmation;
        }

        apply();
        AppendNotice($"{char.ToUpperInvariant(actionText[0])}{actionText[1..]}.");
        return CommandOutcome.Done;
    }
    private void AppendNotice(string text)
    {
        Notice = text + _interlockNotice;
        _interlockNotice = string.Empty;
    }

    private ActuationPrompt BuildPrompt(Camera camera, string actionText, string? consequence = null) => new(
        camera.Id,
        camera.Name,
        actionText,
        Headline: $"{camera.Name.ToUpperInvariant()} IS ON LIVE",
        Detail:
            $"{camera.Name} is the camera on Live. The congregation and the stream are watching its picture right now.\n\n" +
            $"If you confirm, ShoresVid will {actionText}. " +
            (consequence ?? "The Live picture will move while you do it.") +
            $"\n\nCancel leaves {camera.Name} exactly as it is.",
        ConfirmText: $"Yes — {actionText}",
        CancelText: $"Cancel — leave {camera.Name} untouched");

    private void RefreshCameraFlags()
    {
        foreach (var source in _sources)
        {
            source.IsLive = source == _live;
            source.IsNext = source == _next;
            source.IsControlled = source == _controlled;
        }
    }

    /// <summary>A camera left behind by a Cut or by staging another source stops following by itself.</summary>
    private void StopFollowsLeftBehind()
    {
        foreach (var camera in _sources.OfType<Camera>())
        {
            if (camera.IsFollowing && camera != _next && camera != _live)
            {
                camera.FollowState = FollowState.Off;
                Notice = $"{camera.Name} stopped following: it is no longer on Next or Live.";
            }
        }
    }

    private void SetControlled(Source source)
    {
        _controlled = source;
        RefreshCameraFlags();
        RaisePropertyChanged(nameof(Controlled));
        RaisePropertyChanged(nameof(ControlledCamera));
        RaisePropertyChanged(nameof(ControlledShots));
        RaisePropertyChanged(nameof(ControlHeading));
        RaisePropertyChanged(nameof(ControlledIsFixed));
        RaisePropertyChanged(nameof(ControlledCanMove));
    }
}
