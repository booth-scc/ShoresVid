using ShoresVid.Core.Configuration;
using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Previews;

/// <summary>
/// Discovery is the only part of the preview path that can be tested without the runtime: the
/// finder is a seam, and mapping a configured <c>ndiName</c> onto what discovery reports is the
/// decision the screen must show honestly. A missing or duplicated name is never a silent pick.
/// </summary>
public class PreviewSourceDirectoryTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    [Fact]
    public void An_exact_discovered_name_binds_the_camera()
    {
        using var directory = Directory(Cameras(Camera("cam-1", "CAM-1")), [["CAM-1"]]);

        var binding = Assert.Single(directory.Refresh());

        Assert.Equal("cam-1", binding.CameraId);
        Assert.Equal("CAM-1", binding.NdiName);
        Assert.Equal(PreviewBindingState.Found, binding.State);
        Assert.True(binding.IsReady);
    }

    [Fact]
    public void A_missing_source_is_named_with_the_config_field_to_fix()
    {
        using var directory = Directory(Cameras(Camera("cam-1", "CAM-1")), [[]]);

        var binding = Assert.Single(directory.Refresh());

        Assert.Equal(PreviewBindingState.Missing, binding.State);
        Assert.False(binding.IsReady);
        Assert.Contains("CAM-1", binding.Message);
        Assert.Contains("ndiName", binding.Message);
    }

    [Fact]
    public void Matching_is_exact_so_a_case_difference_is_missing_not_a_guess()
    {
        using var directory = Directory(Cameras(Camera("cam-1", "CAM-1")), [["cam-1"]]);

        Assert.Equal(PreviewBindingState.Missing, Assert.Single(directory.Refresh()).State);
    }

    [Fact]
    public void Two_discovered_sources_with_one_name_are_duplicates_not_a_pick()
    {
        using var directory = Directory(Cameras(Camera("cam-1", "CAM-1")), [["CAM-1", "CAM-1"]]);

        var binding = Assert.Single(directory.Refresh());

        Assert.Equal(PreviewBindingState.Duplicate, binding.State);
        Assert.Contains("more than one", binding.Message);
        Assert.Contains("CAM-1", binding.Message);
    }

    [Fact]
    public void Two_cameras_configured_with_one_ndi_name_are_both_duplicates()
    {
        using var directory = Directory(
            Cameras(Camera("cam-1", "CAM-1"), Camera("cam-2", "CAM-1")),
            [["CAM-1"]]);

        var bindings = directory.Refresh();

        Assert.All(bindings, binding => Assert.Equal(PreviewBindingState.Duplicate, binding.State));
        Assert.Contains("cam-1", bindings[0].Message);
        Assert.Contains("cam-2", bindings[0].Message);
        Assert.Contains("ndiName", bindings[0].Message);
    }

    [Fact]
    public void A_source_that_disappears_and_returns_is_reported_each_time()
    {
        var finder = new FakeFinder(["CAM-1"], [], ["CAM-1"]);
        using var directory = new PreviewSourceDirectory(
            Cameras(Camera("cam-1", "CAM-1")),
            finder,
            new DiscoveryOptions(Timeout, Attempts: 1));

        Assert.Equal(PreviewBindingState.Found, Assert.Single(directory.Refresh()).State);
        Assert.Equal(PreviewBindingState.Missing, Assert.Single(directory.Refresh()).State);
        Assert.Equal(PreviewBindingState.Found, Assert.Single(directory.Refresh()).State);
    }

    [Fact]
    public void A_missing_source_is_retried_up_to_the_configured_attempts()
    {
        var finder = new FakeFinder([], ["CAM-1"]);
        using var directory = new PreviewSourceDirectory(
            Cameras(Camera("cam-1", "CAM-1")),
            finder,
            new DiscoveryOptions(Timeout, Attempts: 2));

        Assert.Equal(PreviewBindingState.Found, Assert.Single(directory.Refresh()).State);
        Assert.Equal(2, finder.Calls);
    }

    [Fact]
    public void A_complete_directory_is_not_retried()
    {
        var finder = new FakeFinder(["CAM-1"], ["CAM-1"]);
        using var directory = new PreviewSourceDirectory(
            Cameras(Camera("cam-1", "CAM-1")),
            finder,
            new DiscoveryOptions(Timeout, Attempts: 3));

        directory.Refresh();

        Assert.Equal(1, finder.Calls);
    }

    [Fact]
    public void The_discovery_timeout_is_passed_to_the_finder()
    {
        var finder = new FakeFinder(["CAM-1"]);
        using var directory = new PreviewSourceDirectory(
            Cameras(Camera("cam-1", "CAM-1")),
            finder,
            new DiscoveryOptions(Timeout, Attempts: 1));

        directory.Refresh();

        Assert.Equal(Timeout, Assert.Single(finder.Timeouts));
    }

    [Fact]
    public void Refreshing_keeps_the_latest_bindings()
    {
        var finder = new FakeFinder(["CAM-1"], []);
        using var directory = new PreviewSourceDirectory(
            Cameras(Camera("cam-1", "CAM-1")),
            finder,
            new DiscoveryOptions(Timeout, Attempts: 1));

        directory.Refresh();
        var afterReturning = directory.Refresh();

        Assert.Same(afterReturning, directory.Current);
        Assert.Equal(PreviewBindingState.Missing, Assert.Single(directory.Current).State);
    }

    [Fact]
    public void Discovery_needs_at_least_one_attempt()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PreviewSourceDirectory([], new FakeFinder(), new DiscoveryOptions(Timeout, Attempts: 0)));
    }

    private static CameraConfig Camera(string id, string ndiName) =>
        new(id, id.ToUpperInvariant(), "BirdDog X4 Ultra", "192.168.10.183", CameraKind.Ptz, 1, ndiName);

    private static CameraConfig[] Cameras(params CameraConfig[] cameras) => cameras;

    private static PreviewSourceDirectory Directory(CameraConfig[] cameras, string[][] snapshots) =>
        new(cameras, new FakeFinder(snapshots), new DiscoveryOptions(Timeout, Attempts: 1));

    private sealed class FakeFinder(params string[][] snapshots) : INdiSourceFinder
    {
        private int _calls;

        public int Calls => _calls;

        public List<TimeSpan> Timeouts { get; } = [];

        public IReadOnlyList<string> FindSources(TimeSpan timeout)
        {
            Timeouts.Add(timeout);
            var index = Math.Min(_calls, snapshots.Length - 1);
            _calls++;
            return snapshots.Length == 0 ? [] : snapshots[index];
        }

        public void Dispose()
        {
        }
    }
}
