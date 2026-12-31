using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

namespace ShoresVid.Core.Tests.Models;

/// <summary>
/// The on-disk model check: the checked-in ONNX files match their provenance manifest and load
/// in the pinned ONNX Runtime with the declared input and output tensor names and shapes. No
/// download is involved; the files live in src/ShoresVid.App/Models.
/// </summary>
public class ModelAssetTests
{
    private static readonly string ModelsDirectory = Path.Combine(
        FindRepositoryRoot(), "src", "ShoresVid.App", "Models");

    [Fact]
    public void The_provenance_manifest_matches_the_model_files_on_disk()
    {
        using var provenance = ReadProvenance();
        var models = provenance.RootElement.GetProperty("models").EnumerateArray().ToList();

        Assert.Equal(2, models.Count);
        Assert.False(provenance.RootElement.GetProperty("runtimeDownload").GetBoolean());
        Assert.Equal("LICENSE-APACHE-2.0.txt", provenance.RootElement.GetProperty("licenceFile").GetString());
        Assert.Equal("LICENSES.md", provenance.RootElement.GetProperty("licenceNotes").GetString());

        foreach (var model in models)
        {
            var file = model.GetProperty("file").GetString()!;
            var path = Path.Combine(ModelsDirectory, file);

            Assert.True(File.Exists(path), $"Model file is missing: {path}");
            Assert.Equal("Apache-2.0", model.GetProperty("licence").GetString());

            var declaredHash = model.GetProperty("sha256").GetString()!;
            var actualHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
            Assert.Equal(declaredHash, actualHash);

            var upstream = model.GetProperty("upstream").EnumerateArray().ToList();
            Assert.NotEmpty(upstream);
            foreach (var source in upstream)
            {
                var project = source.GetProperty("project").GetString()!;
                var repository = source.GetProperty("repository").GetString()!;
                Assert.StartsWith("open-mmlab/", project, StringComparison.Ordinal);
                Assert.StartsWith("https://github.com/open-mmlab/", repository, StringComparison.Ordinal);
                Assert.False(string.IsNullOrWhiteSpace(source.GetProperty("commit").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(source.GetProperty("version").GetString()));
            }

            var exportMethod = model.GetProperty("exportMethod");
            Assert.False(string.IsNullOrWhiteSpace(exportMethod.GetProperty("tool").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(exportMethod.GetProperty("script").GetString()));
            Assert.Equal(11, exportMethod.GetProperty("opset").GetInt32());
        }

        var onDiskModels = Directory.GetFiles(ModelsDirectory, "*.onnx")
            .Select(path => Path.GetFileName(path)!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        var declaredModels = models
            .Select(model => model.GetProperty("file").GetString()!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(declaredModels, onDiskModels);
    }

    [Fact]
    public void Both_models_load_in_the_pinned_onnx_runtime_with_the_declared_tensors()
    {
        using var provenance = ReadProvenance();
        var models = provenance.RootElement.GetProperty("models").EnumerateArray()
            .ToDictionary(model => model.GetProperty("id").GetString()!);

        AssertTensorContract(Path.Combine(ModelsDirectory, "yolox_nano_person_416.onnx"), models["yolox-nano-person"],
            inputNames: ["images"],
            inputShape: [1, 3, 416, 416],
            outputNames: ["output"],
            outputShapes: [[1, 3549, 85]]);

        AssertTensorContract(Path.Combine(ModelsDirectory, "rtmpose_m_256x192.onnx"), models["rtmpose-m"],
            inputNames: ["input"],
            inputShape: [1, 3, 256, 192],
            outputNames: ["simcc_x", "simcc_y"],
            outputShapes: [[1, 17, 384], [1, 17, 512]]);
    }

    [Fact]
    public void Notice_and_licence_files_name_both_models_and_their_upstream_projects()
    {
        var notice = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "NOTICE"));
        var licences = File.ReadAllText(Path.Combine(ModelsDirectory, "LICENSES.md"));
        var apache = File.ReadAllText(Path.Combine(ModelsDirectory, "LICENSE-APACHE-2.0.txt"));

        foreach (var text in new[] { notice, licences })
        {
            Assert.Contains("yolox_nano_person_416.onnx", text);
            Assert.Contains("rtmpose_m_256x192.onnx", text);
            Assert.Contains("open-mmlab/mmpose", text);
            Assert.Contains("Apache", text);
        }

        Assert.Contains("open-mmlab/mmdetection", notice);
        Assert.Contains("Apache License", apache);
        Assert.Contains("Open-MMLab", apache);
    }

    [Fact]
    public void No_disallowed_model_artefact_is_in_the_models_folder()
    {
        var names = Directory.GetFiles(ModelsDirectory).Select(path => Path.GetFileName(path)!).ToList();
        foreach (var name in names)
        {
            Assert.DoesNotContain("ultralytics", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("yolov8", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("yolo11", name, StringComparison.OrdinalIgnoreCase);
        }

        var provenanceText = File.ReadAllText(Path.Combine(ModelsDirectory, "provenance.json"));
        Assert.DoesNotContain("ultralytics", provenanceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AGPL", provenanceText, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertTensorContract(
        string modelPath,
        JsonElement manifestEntry,
        string[] inputNames,
        int[] inputShape,
        string[] outputNames,
        int[][] outputShapes)
    {
        Assert.True(File.Exists(modelPath), $"Model file is missing: {modelPath}");

        using var session = new InferenceSession(modelPath);

        var actualInputs = session.InputMetadata.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Dimensions,
            StringComparer.Ordinal);
        var declaredInputs = manifestEntry.GetProperty("inputs").EnumerateArray()
            .ToDictionary(
                input => input.GetProperty("name").GetString()!,
                input => input.GetProperty("shape").EnumerateArray().Select(value => value.GetInt32()).ToArray(),
                StringComparer.Ordinal);

        Assert.Equal(inputNames, actualInputs.Keys.ToArray());
        Assert.Equal(inputShape, actualInputs[inputNames[0]]);
        Assert.Equal(inputNames, declaredInputs.Keys.ToArray());
        Assert.Equal(inputShape, declaredInputs[inputNames[0]]);

        var actualOutputs = session.OutputMetadata.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Dimensions,
            StringComparer.Ordinal);
        var declaredOutputs = manifestEntry.GetProperty("outputs").EnumerateArray()
            .ToDictionary(
                output => output.GetProperty("name").GetString()!,
                output => output.GetProperty("shape").EnumerateArray().Select(value => value.GetInt32()).ToArray(),
                StringComparer.Ordinal);

        Assert.Equal(outputNames, actualOutputs.Keys.ToArray());
        Assert.Equal(outputNames, declaredOutputs.Keys.ToArray());
        for (var index = 0; index < outputNames.Length; index++)
        {
            Assert.Equal(outputShapes[index], actualOutputs[outputNames[index]]);
            Assert.Equal(outputShapes[index], declaredOutputs[outputNames[index]]);
        }
    }

    private static JsonDocument ReadProvenance() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(ModelsDirectory, "provenance.json")));

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ShoresVid.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root (ShoresVid.slnx) above the test output.");
    }
}
