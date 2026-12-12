namespace ShoresVid.Core.Previews;

/// <summary>Overrides for the runtime search; the default is the machine's installed NDI 6.</summary>
/// <param name="RuntimeDirectory">Look here first.</param>
/// <param name="SearchDirectories">
/// When non-null, search exactly these directories (after <paramref name="RuntimeDirectory"/>)
/// instead of the machine defaults. A portable install or a test uses this.
/// </param>
public sealed record NdiRuntimeOptions(
    string? RuntimeDirectory = null,
    IReadOnlyList<string>? SearchDirectories = null);

/// <summary>
/// Finds <c>Processing.NDI.Lib.x64.dll</c> without loading it. The NDI Tools installer sets
/// <c>NDI_RUNTIME_DIR_V6</c> and the research machine has the DLL there; a redistributed app may
/// instead carry it beside the executable (the licence allows that, inside the app folder only),
/// and a developer's PATH is checked last.
/// </summary>
public static class NdiRuntimeLocator
{
    public const string LibraryFileName = "Processing.NDI.Lib.x64.dll";

    public const string RuntimeDirectoryVariable = "NDI_RUNTIME_DIR_V6";

    public static bool TryLocate(
        NdiRuntimeOptions? options,
        out string? path,
        out string searched)
    {
        var directories = CandidateDirectories(options);
        searched = directories.Count == 0 ? "(no candidate directories)" : string.Join("; ", directories);

        foreach (var directory in directories)
        {
            var candidate = Path.Combine(directory, LibraryFileName);
            if (File.Exists(candidate))
            {
                path = candidate;
                return true;
            }
        }

        path = null;
        return false;
    }

    /// <summary>The ordered, de-duplicated directories a search would visit.</summary>
    public static IReadOnlyList<string> CandidateDirectories(NdiRuntimeOptions? options = null)
    {
        var directories = new List<string>();

        Add(options?.RuntimeDirectory);

        if (options?.SearchDirectories is { } explicitDirectories)
        {
            foreach (var directory in explicitDirectories)
            {
                Add(directory);
            }

            return directories;
        }

        Add(Environment.GetEnvironmentVariable(RuntimeDirectoryVariable));
        Add(AppContext.BaseDirectory);
        Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "NDI",
            "NDI 6 Tools",
            "Runtime"));

        var path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(path))
        {
            foreach (var entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                Add(entry);
            }
        }

        return directories;

        void Add(string? directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                return;
            }

            var trimmed = directory.Trim().Trim('"');
            if (trimmed.Length == 0)
            {
                return;
            }

            if (!directories.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                directories.Add(trimmed);
            }
        }
    }
}
