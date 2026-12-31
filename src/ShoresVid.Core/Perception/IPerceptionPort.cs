using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Perception;

/// <summary>
/// The narrow perception port the Follow runtime injects. It runs inference only for Cameras that
/// have called <see cref="StartFollowing"/>, reads their latest Preview frame tap off the steering
/// thread, and exposes the latest observation list without blocking.
/// </summary>
public interface IPerceptionPort : IDisposable
{
    /// <summary>Named ready/warming/unavailable state; never throws.</summary>
    PerceptionAvailability Availability { get; }

    /// <summary>Completes when the off-UI-thread session pre-warm finishes.</summary>
    Task<PerceptionAvailability> Warmup { get; }

    /// <summary>Start perception for one following Camera's tap. Other Cameras run no inference.</summary>
    void StartFollowing(PreviewFrameTap tap);

    /// <summary>Stop perception for a Camera and drop its latest observation.</summary>
    void StopFollowing(string cameraId);

    /// <summary>
    /// The latest observation list from a fresh frame, or null when there is no fresh observation
    /// (stale or missing frame, fault, or not following). An empty list is a fresh frame with no
    /// person. This method never waits for inference.
    /// </summary>
    IReadOnlyList<PersonObservation>? LatestObservations(string cameraId, TimeSpan? maxAge = null);

    /// <summary>
    /// Per-Camera health for the Follow runtime; never throws. A fault is reported with its reason
    /// so Follow can fail closed instead of mistaking it for a Lost person.
    /// </summary>
    PerceptionCameraStatus CameraStatus(string cameraId);
}
