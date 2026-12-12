namespace ShoresVid.Core.Safety;

/// <summary>What happened to one safety stop. A stop that could not be delivered is a result, not silence.</summary>
public enum SafetyStopDelivery
{
    /// <summary>The camera acknowledged the stop.</summary>
    Delivered,

    /// <summary>The stop was sent but the transport could not confirm it, or there was nothing to send it through.</summary>
    Undelivered,

    /// <summary>There was no move in flight or this cause already stopped this motion, so nothing was sent.</summary>
    Skipped,
}

/// <summary>
/// One stop the supervisor decided on: the Camera, why, whether the transport confirmed it, and a
/// detail sentence for the log and the operator. The supervisor is the only owner of this cause.
/// </summary>
public sealed record SafetyStopOutcome(
    string CameraId,
    SafetyStopCause Cause,
    SafetyStopDelivery Delivery,
    string Detail)
{
    public bool Delivered => Delivery == SafetyStopDelivery.Delivered;
}
