namespace ShoresVid.Prototype.OperatorScreen.Core;

public enum CommandOutcome
{
    /// <summary>The command was applied.</summary>
    Done,

    /// <summary>The command was not applied and did not ask; the notice says why.</summary>
    Blocked,

    /// <summary>The command was not applied; a second confirmation is waiting.</summary>
    NeedsConfirmation
}

/// <summary>The second confirmation the Actuation guard demands before moving the Camera on Live.</summary>
public sealed record ActuationPrompt(
    string CameraId,
    string CameraName,
    string ActionText,
    string Headline,
    string Detail,
    string ConfirmText,
    string CancelText);
