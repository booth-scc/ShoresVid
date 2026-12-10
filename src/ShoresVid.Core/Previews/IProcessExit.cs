namespace ShoresVid.Core.Previews;

/// <summary>
/// The process-exit seam. <see cref="PreviewEngine.HardExit"/> uses it so the documented fallback
/// can be tested without killing the test host.
/// </summary>
public interface IProcessExit
{
    void Exit(int exitCode);
}

/// <summary>Terminates this process. Used only after the NDI teardown has been logged.</summary>
public sealed class EnvironmentProcessExit : IProcessExit
{
    public static EnvironmentProcessExit Instance { get; } = new();

    public void Exit(int exitCode) => Environment.Exit(exitCode);
}
