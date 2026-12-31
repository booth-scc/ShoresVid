using ShoresVid.Core.Logging;
using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Tests.Perception;

/// <summary>
/// Model loading and execution-provider selection at the seam. The real ONNX Runtime is used for
/// corrupt files and the on-disk check; a fake session factory proves the DirectML-unavailable
/// fallback selection path without needing a broken GPU.
/// </summary>
public class PerceptionModelLoaderTests
{
    [Fact]
    public void Missing_model_files_report_a_named_model_missing_reason_and_do_not_throw()
    {
        using var directory = new TempDirectory();
        var log = new PerceptionRecordingLog();

        var result = PerceptionModelLoader.Load(
            directory.Path,
            log,
            new PerceptionOptions(),
            new FakeSessionFactory((_, _) => throw new InvalidOperationException("must not be called")));

        Assert.Null(result.Models);
        Assert.Equal(PerceptionStatus.ModelMissing, result.Availability.Status);
        Assert.False(result.Availability.IsReady);
        Assert.StartsWith(PerceptionAvailability.UnavailablePrefix, result.Availability.Message);
        Assert.Contains(PerceptionModelFiles.DetectorFile, result.Availability.Message);
        Assert.Contains(directory.Path, result.Availability.Message);
        var unavailable = Assert.Single(log.Entries, entry => entry.EventName == "perception.unavailable");
        Assert.Equal(LogLevel.Error, unavailable.Level);
        Assert.Equal("ModelMissing", unavailable.Fields!["status"]);
    }

    [Fact]
    public void Corrupt_model_files_report_a_named_model_corrupt_reason()
    {
        using var directory = new TempDirectory();
        directory.Write(PerceptionModelFiles.DetectorFile, "this is not an onnx model");
        directory.Write(PerceptionModelFiles.PoseFile, "this is not an onnx model either");
        var log = new PerceptionRecordingLog();

        var result = PerceptionModelLoader.Load(directory.Path, log, new PerceptionOptions());

        Assert.Null(result.Models);
        Assert.Equal(PerceptionStatus.ModelCorrupt, result.Availability.Status);
        Assert.StartsWith(PerceptionAvailability.UnavailablePrefix, result.Availability.Message);
        Assert.True(
            result.Availability.Message.Contains(PerceptionModelFiles.DetectorFile) ||
            result.Availability.Message.Contains(PerceptionModelFiles.PoseFile));
        var unavailable = Assert.Single(log.Entries, entry => entry.EventName == "perception.unavailable");
        Assert.Equal("ModelCorrupt", unavailable.Fields!["status"]);
    }

    [Fact]
    public void A_missing_native_runtime_reports_a_named_runtime_unavailable_reason()
    {
        using var directory = new TempDirectory();
        directory.Write(PerceptionModelFiles.DetectorFile, "model bytes");
        directory.Write(PerceptionModelFiles.PoseFile, "model bytes");
        var log = new PerceptionRecordingLog();
        var factory = new FakeSessionFactory((_, _) => throw new DllNotFoundException("onnxruntime.dll not found"));

        var result = PerceptionModelLoader.Load(directory.Path, log, new PerceptionOptions(), factory);

        Assert.Null(result.Models);
        Assert.Equal(PerceptionStatus.RuntimeUnavailable, result.Availability.Status);
        Assert.Contains("ONNX Runtime", result.Availability.Message);
        Assert.Contains("onnxruntime.dll", result.Availability.Message);
        Assert.Equal("RuntimeUnavailable", Assert.Single(log.Entries, entry => entry.EventName == "perception.unavailable").Fields!["status"]);
    }

    [Fact]
    public void DirectML_is_chosen_when_both_model_sessions_open_on_it()
    {
        using var directory = new TempDirectory();
        directory.Write(PerceptionModelFiles.DetectorFile, "detector bytes");
        directory.Write(PerceptionModelFiles.PoseFile, "pose bytes");
        var log = new PerceptionRecordingLog();
        var factory = new FakeSessionFactory((_, provider) => new FakeOnnxSession(provider));

        var result = PerceptionModelLoader.Load(directory.Path, log, new PerceptionOptions(), factory);

        Assert.Equal(PerceptionStatus.Ready, result.Availability.Status);
        Assert.Equal(PerceptionExecutionProvider.DirectMl, result.Availability.Provider);
        Assert.Equal(PerceptionExecutionProvider.DirectMl, result.Models!.Provider);
        Assert.Null(result.Availability.FallbackReason);
        Assert.Equal(
            [PerceptionExecutionProvider.DirectMl, PerceptionExecutionProvider.DirectMl],
            factory.OpenedProviders);
        Assert.DoesNotContain(log.Entries, entry => entry.EventName == "perception.provider.fallback");
        var ready = Assert.Single(log.Entries, entry => entry.EventName == "perception.ready");
        Assert.Equal("DirectML", ready.Fields!["provider"]);
    }

    [Fact]
    public void DirectML_unavailable_falls_back_to_CPU_through_the_tested_selection_path()
    {
        using var directory = new TempDirectory();
        directory.Write(PerceptionModelFiles.DetectorFile, "detector bytes");
        directory.Write(PerceptionModelFiles.PoseFile, "pose bytes");
        var log = new PerceptionRecordingLog();
        var factory = new FakeSessionFactory((_, provider) =>
            provider == PerceptionExecutionProvider.DirectMl
                ? throw new InvalidOperationException("DmlExecutionProvider is unavailable on this machine")
                : new FakeOnnxSession(provider));

        var result = PerceptionModelLoader.Load(directory.Path, log, new PerceptionOptions(), factory);

        Assert.Equal(PerceptionStatus.Ready, result.Availability.Status);
        Assert.Equal(PerceptionExecutionProvider.Cpu, result.Availability.Provider);
        Assert.Equal(PerceptionExecutionProvider.Cpu, result.Models!.Provider);
        Assert.Contains("DmlExecutionProvider is unavailable", result.Availability.FallbackReason);
        Assert.Equal(
            [
                PerceptionExecutionProvider.DirectMl,
                PerceptionExecutionProvider.Cpu,
                PerceptionExecutionProvider.Cpu,
            ],
            factory.OpenedProviders);

        var fallback = Assert.Single(log.Entries, entry => entry.EventName == "perception.provider.fallback");
        Assert.Equal(LogLevel.Warning, fallback.Level);
        Assert.Contains("DmlExecutionProvider is unavailable", (string)fallback.Fields!["reason"]!);
        var ready = Assert.Single(log.Entries, entry => entry.EventName == "perception.ready");
        Assert.Equal("CPU", ready.Fields!["provider"]);
        Assert.Contains("DmlExecutionProvider is unavailable", (string)ready.Fields["fallback-reason"]!);
    }

    [Fact]
    public void Partial_DirectML_sessions_are_disposed_when_the_pose_session_fails_and_CPU_falls_back()
    {
        using var directory = new TempDirectory();
        directory.Write(PerceptionModelFiles.DetectorFile, "detector bytes");
        directory.Write(PerceptionModelFiles.PoseFile, "pose bytes");
        var log = new PerceptionRecordingLog();
        var directMlDetector = new FakeOnnxSession(PerceptionExecutionProvider.DirectMl);
        var opened = 0;
        var factory = new FakeSessionFactory((_, provider) =>
        {
            opened++;
            if (provider == PerceptionExecutionProvider.DirectMl)
            {
                if (opened == 1)
                {
                    return directMlDetector;
                }

                throw new InvalidOperationException("DirectML could not compile the pose graph");
            }

            return new FakeOnnxSession(provider);
        });

        var result = PerceptionModelLoader.Load(directory.Path, log, new PerceptionOptions(), factory);

        Assert.Equal(PerceptionStatus.Ready, result.Availability.Status);
        Assert.Equal(PerceptionExecutionProvider.Cpu, result.Models!.Provider);
        Assert.True(directMlDetector.Disposed);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "ShoresVid.PerceptionTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Write(string name, string text) => File.WriteAllText(System.IO.Path.Combine(Path, name), text);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
