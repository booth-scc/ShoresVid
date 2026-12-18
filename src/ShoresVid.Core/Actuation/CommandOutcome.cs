using ShoresVid.Core.Cameras;
using ShoresVid.Core.Safety;

namespace ShoresVid.Core.Actuation;

/// <summary>
/// What the guard did with a command. Every result carries text a volunteer can read: a refusal
/// says which camera and why, and a confirmation says exactly what confirming will do.
/// </summary>
public abstract record CommandOutcome
{
    public abstract string Message { get; }

    /// <summary>Set when this outcome ended Follow and sent an explicit safety stop.</summary>
    public virtual SafetyStopCause? Cause => null;

    /// <summary>How the explicit Follow stop was delivered, when this outcome sent one.</summary>
    public virtual SafetyStopDelivery? Delivery => null;

    /// <summary>True only when an explicit Follow stop was delivered.</summary>
    public virtual bool Delivered => Delivery == SafetyStopDelivery.Delivered;

    /// <summary>The guard permitted the command and it was offered to the transport.</summary>
    public sealed record Applied : CommandOutcome
    {
        public Applied(
            string message,
            IReadOnlyList<CameraMoveResult> transportResults,
            SafetyStopCause? cause = null,
            SafetyStopDelivery? delivery = null)
        {
            Message = message;
            TransportResults = transportResults;
            Cause = cause;
            Delivery = delivery;
        }

        public override string Message { get; }

        public IReadOnlyList<CameraMoveResult> TransportResults { get; }

        public override SafetyStopCause? Cause { get; }

        public override SafetyStopDelivery? Delivery { get; }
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
