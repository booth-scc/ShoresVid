using ShoresVid.Core.Cameras;

namespace ShoresVid.Core.Actuation;

/// <summary>
/// What the screen may say about one source's control link. A fixed source has no control link,
/// so <see cref="State"/> and <see cref="LastPosition"/> are null; an offline Camera keeps the
/// position it last reported, and the screen labels it "last known".
/// </summary>
public sealed record CameraStatus(
    string CameraId,
    CameraConnectionState? State,
    CameraPosition? LastPosition)
{
    /// <summary>False for the Maki and for any id that is not a configured PTZ Camera.</summary>
    public bool HasControlLink => State is not null;
}
