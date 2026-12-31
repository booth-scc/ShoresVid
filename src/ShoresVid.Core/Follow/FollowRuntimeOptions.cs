namespace ShoresVid.Core.Follow;

/// <summary>
/// The Follow runtime's optional knobs: the base Framing rule, controller and tracker mechanics, and
/// the Picture staleness and tick timing. Defaults are the production values; tests may override a
/// knob through one options object rather than a long parameter list.
/// </summary>
public sealed record FollowRuntimeOptions
{
    public FramingRule FramingRule { get; init; } = FramingRule.Default;

    public ControllerOptions ControllerOptions { get; init; } = new();

    public TrackerOptions TrackerOptions { get; init; } = TrackerOptions.Default;

    public TimeSpan FrameStaleAfter { get; init; } = FollowRuntime.DefaultFrameStaleAfter;

    public TimeSpan TickInterval { get; init; } = FollowRuntime.DefaultTickInterval;
}
