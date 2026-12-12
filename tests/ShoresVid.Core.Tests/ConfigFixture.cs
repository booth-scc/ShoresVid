namespace ShoresVid.Core.Tests;

/// <summary>
/// A throwaway config directory: a valid config plus the calibration file it points at.
/// Tests overwrite either file to produce a specific failure.
/// </summary>
internal sealed class ConfigFixture : IDisposable
{
    public const string ValidJson = """
        {
          "schemaVersion": 1,
          "switcher": { "host": "192.168.10.159", "port": 9910 },
          "cameras": [
            {
              "id": "cam-1",
              "name": "Cam-1",
              "model": "BirdDog X4 Ultra",
              "host": "192.168.10.183",
              "kind": "ptz",
              "switcherInput": 1,
              "ndiName": "CAM-1 (BirdDog X4 Ultra)"
            },
            {
              "id": "cam-2s",
              "name": "Cam-2S Maki",
              "model": "Maki Ultra",
              "host": "192.168.10.137",
              "kind": "fixed",
              "switcherInput": 2,
              "ndiName": "CAM-2S (Maki Ultra)"
            },
            {
              "id": "cam-3",
              "name": "Cam-3",
              "model": "BirdDog X4 Ultra",
              "host": "192.168.10.149",
              "kind": "ptz",
              "switcherInput": 3,
              "ndiName": "CAM-3 (BirdDog X4 Ultra)"
            },
            {
              "id": "cam-4",
              "name": "Cam-4",
              "model": "BirdDog X4 Ultra",
              "host": "192.168.10.136",
              "kind": "ptz",
              "switcherInput": 4,
              "ndiName": "CAM-4 (BirdDog X4 Ultra)"
            }
          ],
          "calibrationFile": "calibration/cameras.json",
          "shots": [
            {
              "id": "cam-1-wide",
              "cameraId": "cam-1",
              "name": "Wide",
              "panCounts": -1200,
              "tiltCounts": 340,
              "zoomCounts": 0
            },
            {
              "id": "cam-3-waist",
              "cameraId": "cam-3",
              "name": "Waist – centre",
              "panCounts": null,
              "tiltCounts": null,
              "zoomCounts": null
            }
          ],
          "previews": { "bandwidth": 0 },
          "ui": { "kiosk": true },
          "logging": { "level": "Information" }
        }
        """;

    public const string ValidCalibrationJson = """
        {
          "schemaVersion": 1,
          "measuredAt": null,
          "tool": "tests",
          "notes": null,
          "cameras": []
        }
        """;

    public ConfigFixture(string? configJson = null)
    {
        Root = Path.Combine(Path.GetTempPath(), "ShoresVid.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Root, "calibration"));

        ConfigPath = Path.Combine(Root, "config.json");
        CalibrationPath = Path.Combine(Root, "calibration", "cameras.json");

        File.WriteAllText(CalibrationPath, ValidCalibrationJson);
        File.WriteAllText(ConfigPath, configJson ?? ValidJson);
    }

    public string Root { get; }

    public string ConfigPath { get; }

    public string CalibrationPath { get; }

    public void WriteConfig(string json) => File.WriteAllText(ConfigPath, json);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }
}
