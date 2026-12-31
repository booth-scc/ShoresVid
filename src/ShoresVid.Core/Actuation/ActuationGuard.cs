using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Safety;
using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Actuation;

internal abstract record GuardDecision
{
    public sealed record Allow : GuardDecision;

    public sealed record Confirm(ConfirmationRequest Request) : GuardDecision;

    public sealed record Refuse(string Reason) : GuardDecision;
}

/// <summary>
/// The Actuation guard's policy: operator commands act only on the Camera on Next; the Camera on
/// Live — including either side of an in-progress transition — needs a single-use, expiring
/// confirmation; anything the guard cannot verify is refused. The guard owns no transport call
/// itself, so every refusal can be made before a command reaches a Camera.
/// </summary>
internal sealed class ActuationGuard
{
    public static readonly TimeSpan DefaultConfirmationLifetime = TimeSpan.FromSeconds(5);

    private const string SwitcherUnknownReason =
        "the switcher state is unknown, so no camera move is allowed. Check the switcher connection.";

    private readonly IReadOnlyDictionary<string, CameraConfig> _cameras;
    private volatile IReadOnlyDictionary<string, ShotConfig> _shots;
    private readonly IReadOnlyDictionary<string, ICameraTransport> _transports;
    private readonly CalibrationSet? _calibration;
    private readonly TimeProvider _time;
    private readonly IAppLog _log;
    private readonly TimeSpan _confirmationLifetime;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, FollowBinding> _following = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SafetyStopCause> _lastEnded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FollowEndInfo> _lastEndedInfo = new(StringComparer.Ordinal);
    private readonly List<EndedFollow> _endedFollows = [];
    private PendingConfirmation? _pending;

    public ActuationGuard(
        IReadOnlyList<CameraConfig> cameras,
        IReadOnlyList<ShotConfig> shots,
        IReadOnlyDictionary<string, ICameraTransport> transports,
        TimeProvider time,
        TimeSpan confirmationLifetime,
        IAppLog log,
        CalibrationSet? calibration = null)
    {
        ArgumentNullException.ThrowIfNull(cameras);
        ArgumentNullException.ThrowIfNull(shots);
        ArgumentNullException.ThrowIfNull(transports);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(log);

        if (confirmationLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(confirmationLifetime),
                "A confirmation must have a positive lifetime.");
        }

        _cameras = cameras.ToDictionary(camera => camera.Id, StringComparer.Ordinal);
        _shots = shots.ToDictionary(shot => shot.Id, StringComparer.Ordinal);
        _transports = transports;
        _calibration = calibration;
        _time = time;
        _log = log;
        _confirmationLifetime = confirmationLifetime;
    }

    public CameraConfig Camera(string cameraId) => _cameras[cameraId];

    public bool TryCamera(string cameraId, out CameraConfig camera) =>
        _cameras.TryGetValue(cameraId, out camera!);

    public ShotConfig? Shot(string shotId) =>
        _shots.TryGetValue(shotId, out var shot) ? shot : null;

    /// <summary>
    /// Replaces the shot list after a save. It changes only what recall may name; every policy check
    /// still runs on the next command. A caller cannot use it to move a camera.
    /// </summary>
    public void ReplaceShots(IReadOnlyList<ShotConfig> shots)
    {
        ArgumentNullException.ThrowIfNull(shots);

        var next = shots.ToDictionary(shot => shot.Id, StringComparer.Ordinal);
        lock (_gate)
        {
            _shots = next;
        }
    }

    /// <summary>Decides an operator command. <paramref name="liveAlreadyConfirmed"/> is true only when this call is the acceptance of a confirmation issued for a Live camera.</summary>
    public GuardDecision Evaluate(
        string cameraId,
        CameraCommand command,
        SwitcherSnapshot snapshot,
        bool liveAlreadyConfirmed = false)
    {
        if (command is not StopCamera)
        {
            lock (_gate)
            {
                _lastEnded.Clear();
            }
        }

        if (snapshot.IsUsable)
        {
            PruneFollowsLeftBehind(snapshot);
        }

        if (!TryTarget(cameraId, out var camera, out var transport, out var refusal))
        {
            return new GuardDecision.Refuse(refusal);
        }

        // A stop only ever reduces motion, so it passes through whatever the switcher or the
        // camera is doing; the transport reports whether the camera heard it.
        if (command is StopCamera)
        {
            return new GuardDecision.Allow();
        }

        if (!snapshot.IsUsable)
        {
            return Refuse(camera, command, shot: null, SwitcherUnknownReason);
        }

        if (transport.State != CameraConnectionState.Online)
        {
            return Refuse(
                camera,
                command,
                shot: null,
                transport.State == CameraConnectionState.Offline
                    ? "the camera is offline, so nothing was sent. Check that it is powered and on the network."
                    : "the camera is still connecting, so nothing was sent. Try again when it has answered.");
        }

        var onLive = IsOnLive(snapshot, camera.SwitcherInput);
        var onNext = snapshot.Next == camera.SwitcherInput;

        if (!onLive && !onNext)
        {
            return Refuse(
                camera,
                command,
                shot: null,
                "it is neither on Next nor on Live. The camera controls act only on the Camera on Next, " +
                "so stage it on Next first.");
        }

        if (command is RecallShot recall)
        {
            if (!TryShot(camera, recall, out var shot, out var shotRefusal))
            {
                return new GuardDecision.Refuse(shotRefusal);
            }

            if (!IsMovable(cameraId, transport, command, out var moveRefusal))
            {
                return Refuse(camera, command, shot, moveRefusal);
            }
        }
        else if (!IsMovable(cameraId, transport, command, out var moveRefusal))
        {
            return Refuse(camera, command, shot: null, moveRefusal);
        }

        if (onLive && !liveAlreadyConfirmed)
        {
            return new GuardDecision.Confirm(CreateConfirmation(
                camera,
                command,
                shot: command is RecallShot ? Shot(((RecallShot)command).ShotId) : null,
                incoming: snapshot.Live != camera.SwitcherInput));
        }

        return new GuardDecision.Allow();
    }

    /// <summary>
    /// Follow steering is exempt from the confirmation but still needs a usable switcher, an online
    /// Camera, a target inside travel, and a Camera that is following and is Next or Live.
    /// </summary>
    public GuardDecision EvaluateFollowSteering(
        string cameraId,
        int panVelocity,
        int tiltVelocity,
        int zoomCounts,
        SwitcherSnapshot snapshot)
    {
        var command = new FollowSteer(panVelocity, tiltVelocity, zoomCounts);

        if (!TryTarget(cameraId, out var camera, out var transport, out var refusal))
        {
            return new GuardDecision.Refuse(refusal);
        }

        if (snapshot.IsUsable)
        {
            PruneFollowsLeftBehind(snapshot, exceptCameraId: cameraId);
        }

        if (!IsFollowing(cameraId))
        {
            SafetyStopCause? endedCause;
            lock (_gate)
            {
                _lastEnded.Remove(cameraId, out var cause);
                endedCause = cause;
            }

            var reason = endedCause switch
            {
                SafetyStopCause.SwitcherUnknown when !snapshot.IsUsable => SwitcherUnknownReason,
                SafetyStopCause.LeftNextOrLive when snapshot.IsUsable &&
                    !IsOnNextOrLive(snapshot, camera.SwitcherInput) =>
                    "it is no longer on Next or Live, so its Follow stopped and the steering was not sent.",
                SafetyStopCause.Offline when transport.State != CameraConnectionState.Online =>
                    transport.State == CameraConnectionState.Offline
                        ? "the camera is offline, so the steering was not sent."
                        : "the camera is still connecting, so the steering was not sent.",
                _ => "it is not following, so there is no Follow steering to apply.",
            };
            return Refuse(camera, command, shot: null, reason);
        }

        if (!snapshot.IsUsable)
        {
            EndFollow(
                cameraId,
                SafetyStopCause.SwitcherUnknown,
                "the switcher state is unknown or disconnected",
                snapshot.Phase.ToString(),
                queueStop: true);
            return Refuse(camera, command, shot: null, SwitcherUnknownReason);
        }

        if (transport.State != CameraConnectionState.Online)
        {
            if (transport.State == CameraConnectionState.Offline)
            {
                EndFollow(
                    cameraId,
                    SafetyStopCause.Offline,
                    "the camera went offline",
                    snapshot.Phase.ToString(),
                    queueStop: true);
            }

            return Refuse(
                camera,
                command,
                shot: null,
                transport.State == CameraConnectionState.Offline
                    ? "the camera is offline, so the steering was not sent."
                    : "the camera is still connecting, so the steering was not sent.");
        }

        if (!IsOnNextOrLive(snapshot, camera.SwitcherInput))
        {
            EndFollow(
                cameraId,
                SafetyStopCause.LeftNextOrLive,
                "it is no longer on Next or Live after a Cut or staging change",
                snapshot.Phase.ToString(),
                queueStop: true);
            return Refuse(
                camera,
                command,
                shot: null,
                "it is no longer on Next or Live, so its Follow stopped and the steering was not sent.");
        }

        if (!IsMovable(cameraId, transport, command, out var moveRefusal))
        {
            return Refuse(camera, command, shot: null, moveRefusal);
        }

        return new GuardDecision.Allow();
    }

    public ConfirmationTake Take(string token, string cameraId, CameraCommand command)
    {
        lock (_gate)
        {
            if (_pending is null)
            {
                return ConfirmationTake.None("Refused: no confirmation is waiting. Nothing was moved.");
            }

            if (!string.Equals(_pending.Request.Token, token, StringComparison.Ordinal))
            {
                return ConfirmationTake.None(
                    "Refused: that confirmation is not the one waiting. Nothing was moved.");
            }

            var pending = _pending;
            _pending = null;

            if (_time.GetUtcNow() >= pending.Request.ExpiresAt)
            {
                return ConfirmationTake.Rejected(
                    $"Refused: the confirmation for {PendingName(pending)} expired after " +
                    $"{_confirmationLifetime.TotalSeconds:0} seconds. Nothing was moved.");
            }

            if (!string.Equals(pending.Request.CameraId, cameraId, StringComparison.Ordinal) ||
                pending.Request.Command != command)
            {
                return ConfirmationTake.Rejected(
                    "Refused: that confirmation was for a different camera or command. Nothing was moved.");
            }

            return ConfirmationTake.Matched(pending.Request, pending.ForLive);
        }
    }

    public ConfirmationRequest? Cancel(string token)
    {
        lock (_gate)
        {
            if (_pending is null ||
                !string.Equals(_pending.Request.Token, token, StringComparison.Ordinal))
            {
                return null;
            }

            var request = _pending.Request;
            _pending = null;
            return request;
        }
    }

    public bool IsFollowing(string cameraId)
    {
        lock (_gate)
        {
            return _following.ContainsKey(cameraId);
        }
    }

    /// <summary>The calibration set the guard checks guarded Follow travel against; null when none is loaded.</summary>
    internal CalibrationSet? Calibration => _calibration;

    public IReadOnlyList<string> FollowingCameras
    {
        get
        {
            lock (_gate)
            {
                return [.. _following.Keys];
            }
        }
    }

    /// <summary>The nearest saved Shot a following Camera now holds, or null when it holds none.</summary>
    public string? FollowShot(string cameraId)
    {
        lock (_gate)
        {
            return _following.TryGetValue(cameraId, out var binding) ? binding.ShotId : null;
        }
    }

    /// <summary>The shot size Follow should hold after a manual zoom, or null when none was declared or retargeted.</summary>
    public ShotSize? FollowShotSize(string cameraId)
    {
        lock (_gate)
        {
            return _following.TryGetValue(cameraId, out var binding) ? binding.Size : null;
        }
    }

    public void BindFollow(string cameraId)
    {
        lock (_gate)
        {
            // Re-starting a running Follow keeps its retargeted shot instead of clearing it.
            _lastEnded.Remove(cameraId);
            _lastEndedInfo.Remove(cameraId);
            _following.TryAdd(cameraId, new FollowBinding(null, null));
        }
    }

    /// <summary>The last cause and reason that ended Follow on a Camera; read by the Follow runtime.</summary>
    public FollowEndInfo? LastFollowEnd(string cameraId)
    {
        lock (_gate)
        {
            return _lastEndedInfo.TryGetValue(cameraId, out var ended) ? ended : null;
        }
    }

    public bool EndFollow(
        string cameraId,
        SafetyStopCause cause,
        string reason,
        string switcherPhase,
        bool queueStop)
    {
        string? cameraName;
        lock (_gate)
        {
            if (!_following.Remove(cameraId))
            {
                return false;
            }

            cameraName = _cameras.TryGetValue(cameraId, out var camera) ? camera.Name : cameraId;
            _lastEnded[cameraId] = cause;
            _lastEndedInfo[cameraId] = new FollowEndInfo(cause, reason);
            if (queueStop)
            {
                _endedFollows.Add(new EndedFollow(cameraId, cause));
            }
        }

        _log.Information(
            "actuation.follow.stopped",
            $"{cameraName} stopped following: {reason}.",
            ("camera", cameraId),
            ("command", "follow"),
            ("switcher-phase", switcherPhase),
            ("reason", reason),
            ("cause", cause.ToString()),
            ("outcome", "Stopped"));
        return true;
    }

    public IReadOnlyList<EndedFollow> TakeEndedFollows()
    {
        lock (_gate)
        {
            if (_endedFollows.Count == 0)
            {
                return [];
            }

            var ended = _endedFollows.ToArray();
            _endedFollows.Clear();
            return ended;
        }
    }

    public IReadOnlyList<string> EndAllFollows(
        SafetyStopCause cause,
        string reason,
        string switcherPhase)
    {
        List<string> cameraIds;
        lock (_gate)
        {
            cameraIds = [.. _following.Keys];
            _following.Clear();
            foreach (var cameraId in cameraIds)
            {
                _lastEnded[cameraId] = cause;
                _lastEndedInfo[cameraId] = new FollowEndInfo(cause, reason);
            }
        }

        foreach (var cameraId in cameraIds)
        {
            var name = _cameras.TryGetValue(cameraId, out var camera) ? camera.Name : cameraId;
            _log.Information(
                "actuation.follow.stopped",
                $"{name} stopped following: {reason}.",
                ("camera", cameraId),
                ("command", "follow"),
                ("switcher-phase", switcherPhase),
                ("reason", reason),
                ("cause", cause.ToString()),
                ("outcome", "Stopped"));
        }

        return cameraIds;
    }

    public void RetargetFollow(string cameraId, ShotConfig? shot)
    {
        lock (_gate)
        {
            if (!_following.TryGetValue(cameraId, out var binding))
            {
                return;
            }

            var size = shot?.Size ?? binding.Size;
            _following[cameraId] = new FollowBinding(shot?.Id, size);
        }
    }

    /// <summary>The saved Shot whose zoom is nearest the commanded one, or null when none is saved.</summary>
    public ShotConfig? NearestShot(string cameraId, int zoomCounts)
    {
        ShotConfig? nearest = null;
        var distance = int.MaxValue;

        foreach (var shot in _shots.Values)
        {
            if (!string.Equals(shot.CameraId, cameraId, StringComparison.Ordinal) ||
                shot.ZoomCounts is not { } zoom)
            {
                continue;
            }

            var candidate = Math.Abs(zoom - zoomCounts);
            if (candidate < distance)
            {
                distance = candidate;
                nearest = shot;
            }
        }

        return nearest;
    }

    /// <summary>A camera left behind by a Cut or a staging change stops following by itself (ADR 0004).</summary>
    private void PruneFollowsLeftBehind(SwitcherSnapshot snapshot, string? exceptCameraId = null)
    {
        List<string> leftBehind;

        lock (_gate)
        {
            leftBehind = _following.Keys
                .Where(cameraId =>
                    !string.Equals(cameraId, exceptCameraId, StringComparison.Ordinal) &&
                    _cameras.TryGetValue(cameraId, out var camera) &&
                    !IsOnNextOrLive(snapshot, camera.SwitcherInput))
                .ToList();
        }

        foreach (var cameraId in leftBehind)
        {
            EndFollow(
                cameraId,
                SafetyStopCause.LeftNextOrLive,
                "it is no longer on Next or Live after a Cut or staging change",
                snapshot.Phase.ToString(),
                queueStop: true);
        }
    }

    private bool TryTarget(
        string cameraId,
        out CameraConfig camera,
        out ICameraTransport transport,
        out string refusal)
    {
        if (!_cameras.TryGetValue(cameraId, out var found))
        {
            camera = null!;
            transport = null!;
            refusal = $"Refused: there is no camera '{cameraId}' in the configuration. Nothing was sent.";
            return false;
        }

        camera = found;

        if (camera.Kind != CameraKind.Ptz)
        {
            transport = null!;
            refusal =
                $"Refused: {camera.Name} is a fixed source, so it has no camera controls. Nothing was sent.";
            return false;
        }

        if (!_transports.TryGetValue(cameraId, out var foundTransport))
        {
            transport = null!;
            refusal = $"Refused: {camera.Name} has no camera connection, so nothing was sent.";
            return false;
        }

        transport = foundTransport;
        refusal = string.Empty;
        return true;
    }

    private bool TryShot(
        CameraConfig camera,
        RecallShot recall,
        out ShotConfig? shot,
        out string refusal)
    {
        if (!_shots.TryGetValue(recall.ShotId, out shot))
        {
            refusal =
                $"Refused: there is no shot '{recall.ShotId}' in the configuration. Nothing was sent.";
            return false;
        }

        if (!string.Equals(shot.CameraId, camera.Id, StringComparison.Ordinal))
        {
            var owner = _cameras.TryGetValue(shot.CameraId, out var ownerCamera)
                ? ownerCamera.Name
                : shot.CameraId;
            refusal =
                $"Refused: the shot “{shot.Name}” belongs to {owner}, not {camera.Name}. Nothing was sent.";
            return false;
        }

        if (shot.PanCounts is null || shot.TiltCounts is null || shot.ZoomCounts is null)
        {
            refusal =
                $"Refused: the shot “{shot.Name}” on {camera.Name} has not been saved yet. Nothing was sent.";
            return false;
        }

        if (!ShotCountsInRange(shot))
        {
            refusal =
                $"Refused: the shot “{shot.Name}” on {camera.Name} has counts the camera cannot accept. " +
                "Nothing was sent.";
            return false;
        }

        refusal = string.Empty;
        return true;
    }

    private static bool ShotCountsInRange(ShotConfig shot) =>
        shot.PanCounts is { } pan &&
        CameraRanges.InRange(pan) &&
        shot.TiltCounts is { } tilt &&
        CameraRanges.InRange(tilt) &&
        shot.ZoomCounts is { } zoom &&
        CameraRanges.InRange(zoom);

    private bool IsMovable(string cameraId, ICameraTransport transport, CameraCommand command, out string refusal)
    {
        if (command is StopCamera or RecallShot or StartFollowCommand)
        {
            refusal = string.Empty;
            return true;
        }

        if (transport.LastPosition is not { } position)
        {
            refusal = command is FollowSteer
                ? "the camera has not reported its position, so Follow steering cannot be checked against its calibrated travel. Nothing was sent."
                : "the camera has not reported its position, so a relative move cannot be aimed. Nothing was sent.";
            return false;
        }

        switch (command)
        {
            case PanTiltNudge nudge:
                if (!CameraRanges.InRange(position.PanCounts + (long)nudge.PanCounts) ||
                    !CameraRanges.InRange(position.TiltCounts + (long)nudge.TiltCounts))
                {
                    refusal =
                        "the nudge would move outside the position range the camera reports. Nothing was sent.";
                    return false;
                }

                break;

            case FollowSteer steer:
                if (!TryGetCalibrationSetup(cameraId, out var setup, out var calibrationRefusal))
                {
                    refusal = calibrationRefusal;
                    return false;
                }

                if (!IsFollowSteerWithinTravel(setup, position, steer, out refusal))
                {
                    return false;
                }

                break;

            case ZoomStep zoom:
                if (!CameraRanges.InRange(position.ZoomCounts + (long)zoom.ZoomCounts))
                {
                    refusal =
                        "the zoom step would move outside the position range the camera reports. Nothing was sent.";
                    return false;
                }

                break;
        }

        refusal = string.Empty;
        return true;
    }

    private bool TryGetCalibrationSetup(string cameraId, out CameraSetup setup, out string refusal)
    {
        var calibration = _calibration?.Find(cameraId);
        if (calibration is null)
        {
            setup = null!;
            refusal = _calibration is null
                ? "no calibration file is loaded, so Follow steering cannot be checked against travel. Nothing was sent."
                : $"camera '{cameraId}' has no calibration entry, so Follow steering cannot be checked against travel. Nothing was sent.";
            return false;
        }

        if (!CameraSetup.TryFromCalibration(calibration, out var built, out var readiness))
        {
            setup = null!;
            refusal =
                $"the camera calibration cannot drive it ({readiness}), so Follow steering " +
                "cannot be checked against travel. Nothing was sent.";
            return false;
        }

        setup = built;
        refusal = string.Empty;
        return true;
    }

    private static bool IsFollowSteerWithinTravel(
        CameraSetup setup,
        CameraPosition position,
        FollowSteer steer,
        out string refusal)
    {
        const double epsilon = 1e-6;

        var maxZoom = setup.Lens.MaxPosition ?? 0;
        if (steer.ZoomCounts < 0 || steer.ZoomCounts > maxZoom)
        {
            refusal =
                $"the zoom target {steer.ZoomCounts} is outside the position range the camera is calibrated for " +
                $"(0–{maxZoom:0}). Nothing was sent.";
            return false;
        }

        // Pan/tilt are signed velocity codes, not counts to add to a position: check the
        // commanded direction against the calibrated end stops in room-frame degrees.
        var panDegrees = setup.PanDegreesFromWireCounts(position.PanCounts);
        var tiltDegrees = setup.TiltDegreesFromWireCounts(position.TiltCounts);
        var hasPanTiltDemand = steer.PanVelocity != 0 || steer.TiltVelocity != 0;
        var outsideTravel =
            panDegrees > setup.PanMaxDegrees + epsilon ||
            panDegrees < setup.PanMinDegrees - epsilon ||
            tiltDegrees > setup.TiltMaxDegrees + epsilon ||
            tiltDegrees < setup.TiltMinDegrees - epsilon;

        if (hasPanTiltDemand && outsideTravel)
        {
            refusal =
                "the camera's reported position is outside its calibrated travel, so the steering would leave " +
                "travel. Nothing was sent.";
            return false;
        }

        if (steer.PanVelocity > 0 && panDegrees >= setup.PanMaxDegrees - epsilon)
        {
            refusal =
                "the camera is at the calibrated pan end stop, so steering further would leave travel. Nothing was sent.";
            return false;
        }

        if (steer.PanVelocity < 0 && panDegrees <= setup.PanMinDegrees + epsilon)
        {
            refusal =
                "the camera is at the calibrated pan end stop, so steering further would leave travel. Nothing was sent.";
            return false;
        }

        var tiltRoomDirection = Math.Sign(steer.TiltVelocity) * Math.Sign(setup.TiltSign);
        if (tiltRoomDirection > 0 && tiltDegrees >= setup.TiltMaxDegrees - epsilon)
        {
            refusal =
                "the camera is at the calibrated tilt end stop, so steering further would leave travel. Nothing was sent.";
            return false;
        }

        if (tiltRoomDirection < 0 && tiltDegrees <= setup.TiltMinDegrees + epsilon)
        {
            refusal =
                "the camera is at the calibrated tilt end stop, so steering further would leave travel. Nothing was sent.";
            return false;
        }

        refusal = string.Empty;
        return true;
    }

    private static bool IsOnLive(SwitcherSnapshot snapshot, int input) =>
        snapshot.Live == input ||
        (snapshot.Phase == SwitcherPhase.InTransition && snapshot.LiveInputs.Contains(input));

    internal static bool IsOnNextOrLive(SwitcherSnapshot snapshot, int input) =>
        IsOnLive(snapshot, input) || snapshot.Next == input;

    private ConfirmationRequest CreateConfirmation(
        CameraConfig camera,
        CameraCommand command,
        ShotConfig? shot,
        bool incoming)
    {
        var volunteer = CommandText.Volunteer(command, camera.Name, shot);
        var effect = CommandText.Effect(command, shot);
        var followEffect = IsFollowing(camera.Id)
            ? command switch
            {
                PanTiltNudge or RecallShot => " Confirming also ends Follow on this camera.",
                ZoomStep => " Follow stays running and retargets its shot size.",
                _ => string.Empty,
            }
            : string.Empty;
        var liveSentence = incoming
            ? $"A transition is in progress, so {camera.Name}'s picture is already going on the Live output."
            : $"{camera.Name} is the camera on Live. The congregation and the stream are watching its picture right now.";
        var detail =
            $"{liveSentence}\n\n" +
            $"If you confirm, ShoresVid will {volunteer}. {effect}{followEffect}\n\n" +
            $"Cancel leaves {camera.Name} exactly as it is.";

        var now = _time.GetUtcNow();
        var request = new ConfirmationRequest(
            Token: Guid.NewGuid().ToString("N"),
            CameraId: camera.Id,
            Command: command,
            Headline: incoming
                ? $"{camera.Name.ToUpperInvariant()} IS GOING ON LIVE"
                : $"{camera.Name.ToUpperInvariant()} IS ON LIVE",
            Detail: detail,
            ConfirmText: $"Yes — {volunteer}",
            CancelText: $"Cancel — leave {camera.Name} untouched",
            ExpiresAt: now + _confirmationLifetime);

        lock (_gate)
        {
            _pending = new PendingConfirmation(request, ForLive: true);
        }

        return request;
    }

    private static GuardDecision Refuse(
        CameraConfig camera,
        CameraCommand command,
        ShotConfig? shot,
        string reason) =>
        new GuardDecision.Refuse(
            $"Refused: {CommandText.Volunteer(command, camera.Name, shot)} — {reason}");

    private string PendingName(PendingConfirmation pending) =>
        _cameras.TryGetValue(pending.Request.CameraId, out var camera)
            ? camera.Name
            : pending.Request.CameraId;

    private sealed record PendingConfirmation(ConfirmationRequest Request, bool ForLive);

    private sealed record FollowBinding(string? ShotId, ShotSize? Size);
}

internal sealed record EndedFollow(string CameraId, SafetyStopCause Cause);

internal sealed record FollowEndInfo(SafetyStopCause Cause, string Reason);

internal enum ConfirmationTakeKind
{
    Matched,
    Rejected,
    None,
}

internal readonly record struct ConfirmationTake(
    ConfirmationTakeKind Kind,
    ConfirmationRequest? Request,
    bool ForLive,
    string Reason)
{
    public static ConfirmationTake Matched(ConfirmationRequest request, bool forLive) =>
        new(ConfirmationTakeKind.Matched, request, forLive, string.Empty);

    public static ConfirmationTake Rejected(string reason) =>
        new(ConfirmationTakeKind.Rejected, null, false, reason);

    public static ConfirmationTake None(string reason) =>
        new(ConfirmationTakeKind.None, null, false, reason);
}
