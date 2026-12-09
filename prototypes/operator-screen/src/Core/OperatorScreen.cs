namespace ShoresVid.Prototype.OperatorScreen.Core;

/// <summary>
/// The operator screen's behaviour, with no Avalonia in sight so it can be tested headlessly.
/// The Actuation guard lives here: every operator-commanded move passes through <see cref="Execute"/>.
/// </summary>
public sealed class OperatorScreen : ObservableObject
{
    private readonly List<Camera> _cameras;
    private Camera _live;
    private Camera _next;
    private Camera _controlled;
    private bool _controlsMoveLiveCamera;
    private ActuationPrompt? _pendingPrompt;
    private Action? _pendingApply;
    private string _notice = string.Empty;

    private OperatorScreen(IEnumerable<Camera> cameras, string liveCameraId, string nextCameraId)
    {
        _cameras = cameras.ToList();
        if (_cameras.Select(camera => camera.Id).Distinct().Count() != _cameras.Count)
        {
            throw new ArgumentException("Camera ids must be unique.", nameof(cameras));
        }

        _live = Camera(liveCameraId);
        _next = Camera(nextCameraId);
        _controlled = _next;
        RefreshCameraFlags();
    }

    public static OperatorScreen CreateDefault()
    {
        var cameras = new[]
        {
            new Camera(
                new CameraDefinition("Cam-1", "Cam-1", CameraKind.Ptz, "X4 Ultra · back left"),
                CameraPosition.Neutral,
                SeedShots(panOffset: 0)),
            new Camera(
                new CameraDefinition("Cam-2S", "Cam-2S Maki", CameraKind.Fixed, "Maki Ultra · back wall, centre"),
                CameraPosition.Neutral),
            new Camera(
                new CameraDefinition("Cam-3", "Cam-3", CameraKind.Ptz, "X4 Ultra · back wall, above Maki"),
                CameraPosition.Neutral,
                SeedShots(panOffset: 4)),
            new Camera(
                new CameraDefinition("Cam-4", "Cam-4", CameraKind.Ptz, "X4 Ultra · stage right"),
                CameraPosition.Neutral,
                SeedShots(panOffset: -4))
        };

        return new OperatorScreen(cameras, liveCameraId: "Cam-1", nextCameraId: "Cam-3");
    }

    private static IReadOnlyList<Shot> SeedShots(double panOffset) => new[]
    {
        new Shot("Wide", ShotSize.Full, new CameraPosition(panOffset, 0, 0)),
        new Shot("Waist – centre", ShotSize.Waist, new CameraPosition(panOffset, 5, 0.45)),
        new Shot("Close – lectern", ShotSize.Close, new CameraPosition(panOffset + 8, 5, 0.8))
    };

    public IReadOnlyList<Camera> Cameras => _cameras;

    public Camera Live => _live;

    public Camera Next => _next;

    /// <summary>The camera the control panel moves. Normally the Camera on Next.</summary>
    public Camera Controlled => _controlled;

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

    public string ControlHeading => ControlsMoveLiveCamera
        ? $"These controls move {Controlled.Name} · ON LIVE"
        : $"These controls move {Controlled.Name} · NEXT";

    /// <summary>View-facing: the Maki has no movement controls, so the panel swaps to an explanation.</summary>
    public bool ControlledIsFixed => !Controlled.CanMove;

    /// <summary>View-facing positive twin of <see cref="ControlledIsFixed"/>.</summary>
    public bool ControlledCanMove => Controlled.CanMove;

    public Camera Camera(string id) =>
        _cameras.SingleOrDefault(camera => camera.Id == id)
        ?? throw new ArgumentException($"No camera with id '{id}'.", nameof(id));

    /// <summary>
    /// A camera tile was clicked. A tile that is not on Live becomes the Camera on Next; the tile that is
    /// on Live may only be taken over through the Actuation guard's second confirmation.
    /// </summary>
    public CommandOutcome Stage(Camera camera)
    {
        if (camera == _live)
        {
            if (!camera.CanMove)
            {
                Notice = $"{camera.Name} is on Live, but it is a fixed camera — there is nothing to move.";
                return CommandOutcome.Blocked;
            }

            var actionText = ControlsMoveLiveCamera
                ? $"keep moving {camera.Name}, the camera on LIVE"
                : $"take the controls and move {camera.Name}, the camera on LIVE";
            PendingPrompt = BuildPrompt(camera, actionText);
            _pendingApply = () =>
            {
                ControlsMoveLiveCamera = true;
                SetControlled(camera);
            };
            Notice = $"Waiting for confirmation before the controls move {camera.Name} on LIVE.";
            return CommandOutcome.NeedsConfirmation;
        }

        if (camera == _next)
        {
            ReturnControlsToNext();
            Notice = $"Controls are already on {camera.Name} · NEXT.";
            return CommandOutcome.Done;
        }

        _next = camera;
        RaisePropertyChanged(nameof(Next));
        ControlsMoveLiveCamera = false;
        SetControlled(camera);
        RefreshCameraFlags();
        StopFollowsLeftBehind();
        Notice = $"{camera.Name} is now on Next. The next Cut puts it on Live.";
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
        Notice = $"Confirmed — {actionText}.";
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
        Notice = $"Cancelled — {cameraName} was not moved.";
    }

    public CommandOutcome Nudge(Camera camera, double panDelta, double tiltDelta)
    {
        var action = DescribeNudge(camera, panDelta, tiltDelta);
        return Execute(camera, action, () =>
            camera.Position = camera.Position.Nudged(panDelta, tiltDelta));
    }

    public CommandOutcome Zoom(Camera camera, double delta)
    {
        var before = camera.Position;
        var after = before.Zoomed(delta);
        var action =
            $"zoom {camera.Name} {(delta >= 0 ? "in" : "out")} ({before.ZoomPercent:0} % → {after.ZoomPercent:0} %)";
        return Execute(camera, action, () => camera.Position = after);
    }

    public CommandOutcome Recall(Camera camera, Shot shot)
    {
        if (!camera.Shots.Contains(shot))
        {
            Notice = $"That shot does not belong to {camera.Name}.";
            return CommandOutcome.Blocked;
        }

        var action = $"recall the shot “{shot.Name}” on {camera.Name} ({shot.SizeText} shot)";
        return Execute(camera, action, () => camera.Position = shot.Position);
    }

    /// <summary>
    /// Follow belongs to its camera: it starts on Next (or on Live through the guard) and then keeps
    /// running while that camera is Next or Live, through a Cut to it and while another camera is staged.
    /// </summary>
    public CommandOutcome StartFollow(Camera camera)
    {
        if (!camera.CanFollow)
        {
            Notice = $"{camera.Name} is a fixed camera. It cannot follow.";
            return CommandOutcome.Blocked;
        }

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
                "Follow will steer it continuously while it is on Next or Live, and will carry on when it goes Live, " +
                "until you stop it.");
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

    private CommandOutcome Execute(
        Camera camera,
        string actionText,
        Action apply,
        bool armsLiveControl = true,
        string? consequence = null)
    {
        if (!camera.CanMove)
        {
            Notice = $"{camera.Name} is a fixed camera. It has no pan, tilt or zoom.";
            return CommandOutcome.Blocked;
        }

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
            Notice = $"Waiting for confirmation before moving {camera.Name} on LIVE.";
            return CommandOutcome.NeedsConfirmation;
        }

        apply();
        Notice = $"{char.ToUpperInvariant(actionText[0])}{actionText[1..]}.";
        return CommandOutcome.Done;
    }

    private ActuationPrompt BuildPrompt(Camera camera, string actionText, string? consequence = null) => new(
        camera.Id,
        camera.Name,
        actionText,
        Headline: $"{camera.Name.ToUpperInvariant()} IS ON LIVE",
        Detail:
            $"{camera.Name} is the camera on Live. The congregation and the stream are watching its picture right now.\n\n" +
            $"If you confirm, ShoresVid will {actionText}. " +
            (consequence ?? "The picture on air will move while you do it.") +
            $"\n\nCancel leaves {camera.Name} exactly as it is.",
        ConfirmText: $"Yes — {actionText}",
        CancelText: $"Cancel — leave {camera.Name} untouched");

    private void RefreshCameraFlags()
    {
        foreach (var camera in _cameras)
        {
            camera.IsLive = camera == _live;
            camera.IsNext = camera == _next;
            camera.IsControlled = camera == _controlled;
        }
    }

    /// <summary>A camera left behind by a Cut or by staging another camera stops following by itself.</summary>
    private void StopFollowsLeftBehind()
    {
        foreach (var camera in _cameras)
        {
            if (camera.IsFollowing && camera != _next && camera != _live)
            {
                camera.FollowState = FollowState.Off;
                Notice = $"{camera.Name} stopped following: it is no longer on Next or Live.";
            }
        }
    }

    private void SetControlled(Camera camera)
    {
        _controlled = camera;
        RefreshCameraFlags();
        RaisePropertyChanged(nameof(Controlled));
        RaisePropertyChanged(nameof(ControlHeading));
        RaisePropertyChanged(nameof(ControlledIsFixed));
        RaisePropertyChanged(nameof(ControlledCanMove));
    }
}
