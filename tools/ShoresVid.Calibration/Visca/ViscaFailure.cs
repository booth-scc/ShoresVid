namespace ShoresVid.Calibration.Visca;

public enum ViscaFailureKind
{
    /// <summary>Nothing answered ICMP, TCP and VISCA: the camera is probably powered off or off-network.</summary>
    HostUnreachable,

    /// <summary>The host answers something else but never answered a VISCA packet.</summary>
    NoReply,

    /// <summary>A datagram arrived but its header, length or payload was not a valid reply.</summary>
    MalformedReply,

    /// <summary>The camera answered with a VISCA error reply.</summary>
    CameraError,

    /// <summary>No device at this address accepted a connection.</summary>
    ConnectionFailed,

    /// <summary>The camera answered but the measurement could not produce a trustworthy number.</summary>
    Measurement,

    /// <summary>The operation was cancelled by the operator.</summary>
    Canceled,
}

public sealed class ViscaFailure : Exception
{
    public ViscaFailure(ViscaFailureKind kind, string ip, string message, string? detail = null)
        : base(message)
    {
        Kind = kind;
        Ip = ip;
        Detail = detail;
    }

    public ViscaFailureKind Kind { get; }

    public string Ip { get; }

    public string? Detail { get; }
}
