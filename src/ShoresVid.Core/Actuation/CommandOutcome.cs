using ShoresVid.Core.Cameras;

namespace ShoresVid.Core.Actuation;

/// <summary>
/// What the guard did with a command. Every result carries text a volunteer can read: a refusal
/// says which camera and why, and a confirmation says exactly what confirming will do.
/// </summary>
public abstract record CommandOutcome
{
    public abstract string Message { get; }

    /// <summary>The guard permitted the command and it was offered to the transport.</summary>
    public sealed record Applied : CommandOutcome
    {
        public Applied(string message, IReadOnlyList<CameraMoveResult> transportResults)
        {
            Message = message;
            TransportResults = transportResults;
        }

        public override string Message { get; }

        public IReadOnlyList<CameraMoveResult> TransportResults { get; }
    }

    /// <summary>The command was not sent; a single-use confirmation now waits.</summary>
    public sealed record NeedsConfirmation(ConfirmationRequest Request) : CommandOutcome
    {
        public override string Message => $"Waiting for confirmation: {Request.ConfirmText}.";
    }

    /// <summary>The command was not sent and no confirmation is waiting.</summary>
    public sealed record Refused(string Reason) : CommandOutcome
    {
        public override string Message => Reason;
    }
}

/// <summary>
/// The second confirmation the Actuation guard demands before its camera's picture changes.
/// The token is single-use, bound to <see cref="CameraId"/> and <see cref="Command"/>, and
/// expires at <see cref="ExpiresAt"/>.
/// </summary>
public sealed record ConfirmationRequest(
    string Token,
    string CameraId,
    CameraCommand Command,
    string Headline,
    string Detail,
    string ConfirmText,
    string CancelText,
    DateTimeOffset ExpiresAt);
