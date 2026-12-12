using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;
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
    private readonly TimeProvider _time;
    private readonly IAppLog _log;
    private readonly TimeSpan _confirmationLifetime;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string?> _following = new(StringComparer.Ordinal);
    private PendingConfirmation? _pending;

    public ActuationGuard(
        IReadOnlyList<CameraConfig> cameras,
        IReadOnlyList<ShotConfig> shots,
        IReadOnlyDictionary<string, ICameraTransport> transports,
        TimeProvider time,
        TimeSpan confirmationLifetime,
        IAppLog log)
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
        _time = time;
        _log = log;
        _confirmationLifetime = confirmationLifetime;
    }

    public CameraConfig Camera(string cameraId) => _cameras[cameraId];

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

            if (!IsMovable(transport, command, out var moveRefusal))
            {
                return Refuse(camera, command, shot, moveRefusal);
            }
        }
        else if (!IsMovable(transport, command, out var moveRefusal))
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

    /// <summary>Follow steering is exempt from the confirmation but still needs a usable switcher and a Camera that is Next or Live.</summary>
    public GuardDecision EvaluateFollowSteering(string cameraId, int panCounts, int tiltCounts, SwitcherSnapshot snapshot)
    {
        var command = new FollowSteer(panCounts, tiltCounts);

        if (!TryTarget(cameraId, out var camera, out var transport, out var refusal))
        {
            return new GuardDecision.Refuse(refusal);
        }

        if (!IsFollowing(cameraId))
        {
            return Refuse(camera, command, shot: null, "it is not following, so there is no Follow steering to apply.");
        }

        if (!snapshot.IsUsable)
        {
            return Refuse(camera, command, shot: null, SwitcherUnknownReason);
        }

        if (transport.State != CameraConnectionState.Online)
        {
            return Refuse(camera, command, shot: null, "the camera is offline, so the steering was not sent.");
        }

        if (!IsOnNextOrLive(snapshot, camera.SwitcherInput))
        {
            EndFollow(cameraId);
            return Refuse(
                camera,
                command,
                shot: null,
                "it is no longer on Next or Live, so its Follow stopped and the steering was not sent.");
        }

        if (!IsMovable(transport, command, out var moveRefusal))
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

    /// <summary>
    /// The nearest saved Shot a following Camera now holds, or null when it holds none. Recorded
    /// for the Follow runtime that does not exist yet: internal, and only a test reads it.
    /// </summary>
    public string? FollowShot(string cameraId)
    {
        lock (_gate)
        {
            return _following.TryGetValue(cameraId, out var shotId) ? shotId : null;
        }
    }

    public void BindFollow(string cameraId)
    {
        lock (_gate)
        {
            // Re-starting a running Follow keeps its retargeted shot instead of clearing it.
            _following.TryAdd(cameraId, null);
        }
    }

    public bool EndFollow(string cameraId)
    {
        lock (_gate)
        {
            return _following.Remove(cameraId);
        }
    }

    public void RetargetFollow(string cameraId, string? shotId)
    {
        lock (_gate)
        {
            if (_following.ContainsKey(cameraId))
            {
                _following[cameraId] = shotId;
            }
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
    private void PruneFollowsLeftBehind(SwitcherSnapshot snapshot)
    {
        List<string> leftBehind = [];

        lock (_gate)
        {
            foreach (var cameraId in _following.Keys)
            {
                if (_cameras.TryGetValue(cameraId, out var camera) &&
                    !IsOnNextOrLive(snapshot, camera.SwitcherInput))
                {
                    leftBehind.Add(cameraId);
                }
            }

            foreach (var cameraId in leftBehind)
            {
                _following.Remove(cameraId);
                var name = _cameras.TryGetValue(cameraId, out var camera) ? camera.Name : cameraId;
                _log.Information(
                    "actuation.follow.stopped",
                    $"{name} stopped following: it is no longer on Next or Live.",
                    ("camera", cameraId),
                    ("command", "follow"),
                    ("switcher-phase", snapshot.Phase.ToString()),
                    ("reason", "it is no longer on Next or Live after a Cut or staging change"),
                    ("outcome", "Stopped"));
            }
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

    private static bool IsMovable(ICameraTransport transport, CameraCommand command, out string refusal)
    {
        if (command is StopCamera or RecallShot or StartFollowCommand)
        {
            refusal = string.Empty;
            return true;
        }

        if (transport.LastPosition is not { } position)
        {
            refusal =
                "the camera has not reported its position, so a relative move cannot be aimed. Nothing was sent.";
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
                if (!CameraRanges.InRange(position.PanCounts + (long)steer.PanCounts) ||
                    !CameraRanges.InRange(position.TiltCounts + (long)steer.TiltCounts))
                {
                    refusal =
                        "the steering would move outside the position range the camera reports. Nothing was sent.";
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

    private static bool IsOnLive(SwitcherSnapshot snapshot, int input) =>
        snapshot.Live == input ||
        (snapshot.Phase == SwitcherPhase.InTransition && snapshot.LiveInputs.Contains(input));

    private static bool IsOnNextOrLive(SwitcherSnapshot snapshot, int input) =>
        IsOnLive(snapshot, input) || snapshot.Next == input;

    private ConfirmationRequest CreateConfirmation(
        CameraConfig camera,
        CameraCommand command,
        ShotConfig? shot,
        bool incoming)
    {
        var volunteer = CommandText.Volunteer(command, camera.Name, shot);
        var effect = CommandText.Effect(command, shot);
        var liveSentence = incoming
            ? $"A transition is in progress, so {camera.Name}'s picture is already going on the Live output."
            : $"{camera.Name} is the camera on Live. The congregation and the stream are watching its picture right now.";
        var detail =
            $"{liveSentence}\n\n" +
            $"If you confirm, ShoresVid will {volunteer}. {effect}\n\n" +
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
}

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
