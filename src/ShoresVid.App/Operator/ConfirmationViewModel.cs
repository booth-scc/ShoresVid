using ShoresVid.Core.Actuation;

namespace ShoresVid.App.Operator;

/// <summary>
/// The guard's waiting confirmation, carried to the screen verbatim. The headline, the exact
/// command, the effect on the Live picture and both button labels are the guard's text; the view
/// does not paraphrase them.
/// </summary>
public sealed record ConfirmationViewModel(
    string Token,
    string CameraId,
    CameraCommand Command,
    string Headline,
    string Detail,
    string ConfirmText,
    string CancelText,
    DateTimeOffset ExpiresAt)
{
    public static ConfirmationViewModel From(ConfirmationRequest request) => new(
        request.Token,
        request.CameraId,
        request.Command,
        request.Headline,
        request.Detail,
        request.ConfirmText,
        request.CancelText,
        request.ExpiresAt);

    public bool HasExpired(DateTimeOffset now) => now >= ExpiresAt;
}
