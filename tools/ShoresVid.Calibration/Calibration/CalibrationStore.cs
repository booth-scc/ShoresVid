using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShoresVid.Calibration.Calibration;

public static class CalibrationStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static CalibrationFile Load(string path)
    {
        if (!File.Exists(path))
        {
            return CreateSkeleton();
        }

        var json = File.ReadAllText(path, Encoding.UTF8);
        var file = JsonSerializer.Deserialize<CalibrationFile>(json, JsonOptions);
        return file ?? CreateSkeleton();
    }

    public static void Save(string path, CalibrationFile file)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(file, JsonOptions) + Environment.NewLine;
        File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static void Upsert(CalibrationFile file, CameraCalibration camera)
    {
        var index = file.Cameras.FindIndex(c =>
            string.Equals(c.Id, camera.Id, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            file.Cameras[index] = camera;
        }
        else
        {
            file.Cameras.Add(camera);
        }
    }

    public static CalibrationFile CreateSkeleton()
    {
        var file = new CalibrationFile
        {
            MeasuredAt = null,
            Notes = "No powered calibration run has completed. Every measured field is null; " +
                    "referenceDefaults holds documented vendor numbers only, not measurements.",
        };
        foreach (var spec in CameraCatalog.All)
        {
            file.Cameras.Add(new CameraCalibration
            {
                Id = spec.Id,
                Model = spec.Model,
                Ip = spec.Ip,
                Fixed = spec.Fixed,
                Status = spec.Fixed ? "fixed" : "uncalibrated",
                Notes = NotesFor(spec),
                ReferenceDefaults = spec.Fixed ? null : new ReferenceDefaults(),
            });
        }

        return file;
    }

    /// <summary>
    /// Resolves the default output file: an explicit path wins, otherwise walk up from the
    /// working directory to the repository root (the directory holding .git or calibration/).
    /// </summary>
    public static string ResolveOutputPath(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return Path.GetFullPath(explicitPath);
        }

        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")) ||
                Directory.Exists(Path.Combine(directory.FullName, "calibration")))
            {
                return Path.Combine(directory.FullName, "calibration", "cameras.json");
            }

            directory = directory.Parent;
        }

        return Path.Combine(Directory.GetCurrentDirectory(), "calibration", "cameras.json");
    }

    private static string NotesFor(CameraSpec spec) => spec.Id switch
    {
        "cam-1" => "Back left, seen from the booth. X4 Ultra: pan/tilt/zoom calibration required.",
        "cam-2s" => "Maki Ultra on the back wall, centre. Fixed box camera: never a follower, no PTZ calibration.",
        "cam-3" => "High on the back wall above the Maki. X4 Ultra: pan/tilt/zoom calibration required.",
        "cam-4" => "Near the stage, far right. X4 Ultra: pan/tilt/zoom calibration required.",
        _ => string.Empty,
    };
}
