using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Previews;

/// <summary>
/// A machine without NDI must still run the app. The module's job is to say what is wrong and
/// what to do, once, in words the volunteer's helper can act on: these tests pin that message and
/// the locator's search order without loading a native library.
/// </summary>
public class NdiRuntimeLocatorTests
{
    [Fact]
    public void A_runtime_in_the_explicit_directory_is_located()
    {
        using var directory = new TempDirectory();
        var path = directory.Touch(NdiRuntimeLocator.LibraryFileName);

        Assert.True(NdiRuntimeLocator.TryLocate(
            new NdiRuntimeOptions(SearchDirectories: [directory.Path]), out var located, out _));
        Assert.Equal(path, located);
    }

    [Fact]
    public void A_missing_runtime_lists_every_place_that_was_searched()
    {
        using var directory = new TempDirectory();

        Assert.False(NdiRuntimeLocator.TryLocate(
            new NdiRuntimeOptions(SearchDirectories: [directory.Path]), out var located, out var searched));
        Assert.Null(located);
        Assert.Contains(directory.Path, searched);
        Assert.Contains(NdiRuntimeLocator.LibraryFileName, NdiRuntimeInfo.RuntimeNotFound(searched).Message);
    }

    [Fact]
    public void The_not_found_message_is_the_sentence_the_screen_shows_and_names_the_fix()
    {
        var info = NdiRuntimeInfo.RuntimeNotFound(@"C:\no-such-folder");

        Assert.Equal(NdiRuntimeStatus.RuntimeNotFound, info.Status);
        Assert.False(info.IsAvailable);
        Assert.StartsWith("Preview unavailable — NDI runtime not found", info.Message);
        Assert.Contains(NdiRuntimeLocator.LibraryFileName, info.Message);
        Assert.Contains("NDI_RUNTIME_DIR_V6", info.Message);
        Assert.Contains("https://ndi.video/tools", info.Message);
        Assert.Contains(@"C:\no-such-folder", info.Message);
    }

    [Fact]
    public void A_missing_export_message_names_the_runtime_the_export_and_the_abi_pin()
    {
        var info = NdiRuntimeInfo.ExportMissing(@"C:\NDI\Processing.NDI.Lib.x64.dll", "NDIlib_recv_capture_v3");

        Assert.Equal(NdiRuntimeStatus.ExportMissing, info.Status);
        Assert.False(info.IsAvailable);
        Assert.StartsWith("Preview unavailable", info.Message);
        Assert.Contains(@"C:\NDI\Processing.NDI.Lib.x64.dll", info.Message);
        Assert.Contains("NDIlib_recv_capture_v3", info.Message);
        Assert.Contains("NDI 6", info.Message);
    }

    [Fact]
    public void An_initialise_failure_is_not_reported_as_missing()
    {
        var info = NdiRuntimeInfo.InitialiseFailed(@"C:\NDI\Processing.NDI.Lib.x64.dll");

        Assert.Equal(NdiRuntimeStatus.InitialiseFailed, info.Status);
        Assert.False(info.IsAvailable);
        Assert.StartsWith("Preview unavailable", info.Message);
        Assert.Contains("NDIlib_initialize", info.Message);
    }

    [Fact]
    public void A_ready_runtime_has_no_message_to_show()
    {
        var info = new NdiRuntimeInfo(NdiRuntimeStatus.Ready, "NDI runtime ready.", @"C:\NDI\Processing.NDI.Lib.x64.dll");

        Assert.True(info.IsAvailable);
        Assert.Equal(@"C:\NDI\Processing.NDI.Lib.x64.dll", info.RuntimePath);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "ShoresVid.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string Touch(string fileName)
        {
            var path = System.IO.Path.Combine(Path, fileName);
            File.WriteAllText(path, string.Empty);
            return path;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temp directory is not worth failing a test over.
            }
        }
    }
}
