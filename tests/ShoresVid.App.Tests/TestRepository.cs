namespace ShoresVid.App.Tests;

/// <summary>The repository root and paths under it, found above the test output.</summary>
internal static class TestRepository
{
    public static string Root { get; } = FindRoot();

    public static string PathTo(params string[] parts) =>
        Path.Combine([Root, .. parts]);

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ShoresVid.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException(
            "Could not find the repository root (ShoresVid.slnx) above the test output.");
    }
}
