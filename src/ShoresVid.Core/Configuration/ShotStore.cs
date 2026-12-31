using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShoresVid.Core.Cameras;

namespace ShoresVid.Core.Configuration;

/// <summary>Why a Shot save did or did not happen. Every failure carries a volunteer-facing sentence.</summary>
public enum ShotSaveStatus
{
    Saved,
    BlankName,
    DuplicateName,
    CameraNotFound,
    NotACamera,
    UnavailablePosition,
    ConfigInvalid,
    WriteFailed,
}

/// <summary>
/// One save's result. <see cref="Shots"/> is the reloaded list a screen can apply in place; it is
/// the old list on a refusal so the grid does not change.
/// </summary>
public sealed record ShotSaveResult(
    ShotSaveStatus Status,
    string Message,
    ShotConfig? Shot,
    IReadOnlyList<ShotConfig> Shots)
{
    public bool Saved => Status == ShotSaveStatus.Saved;
}

/// <summary>
/// The minimal Shot save path: append one named framing for one Camera to <c>shots[]</c>, preserving
/// every other field in the config file. It validates first, writes a temp file in the same folder,
/// and replaces the config only when that write succeeded, so a failure leaves the old file exactly
/// as it was. It sends no camera command; the Actuation guard is not involved.
/// </summary>
public static class ShotStore
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static ShotSaveResult Save(
        string configPath,
        string cameraId,
        string name,
        CameraPosition? position,
        ShotSize? size = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);

        var load = ConfigLoader.Load(configPath);
        if (load.Config is not { } config || load.Errors.Count > 0)
        {
            var reason = string.Join(" ", load.Errors.Select(error => $"{error.Code}: {error.Message}"));
            return Refuse(
                ShotSaveStatus.ConfigInvalid,
                $"Nothing was saved: the config at “{load.ConfigPath}” is not valid. {reason}".TrimEnd(),
                []);
        }

        var shots = config.Shots;
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return Refuse(ShotSaveStatus.BlankName, "Nothing was saved: type a name for the shot first.", shots);
        }

        var camera = config.Cameras.FirstOrDefault(
            candidate => string.Equals(candidate.Id, cameraId, StringComparison.Ordinal));

        if (camera is null)
        {
            return Refuse(
                ShotSaveStatus.CameraNotFound,
                $"Nothing was saved: there is no camera '{cameraId}' in the configuration.",
                shots);
        }

        if (camera.Kind != CameraKind.Ptz)
        {
            return Refuse(
                ShotSaveStatus.NotACamera,
                $"Nothing was saved: {camera.Name} is a fixed source, so it has no shots.",
                shots);
        }

        if (position is not { } value)
        {
            return Refuse(
                ShotSaveStatus.UnavailablePosition,
                $"Nothing was saved: {camera.Name} has not reported its position yet.",
                shots);
        }

        if (shots.Any(shot =>
                string.Equals(shot.CameraId, camera.Id, StringComparison.Ordinal) &&
                string.Equals(shot.Name.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            return Refuse(
                ShotSaveStatus.DuplicateName,
                $"{camera.Name} already has a shot called “{trimmed}”. Nothing was saved; choose another name.",
                shots);
        }

        var saved = new ShotConfig(
            MakeId(camera.Id, trimmed, shots),
            camera.Id,
            trimmed,
            value.PanCounts,
            value.TiltCounts,
            value.ZoomCounts,
            size);

        string original;
        JsonObject root;
        try
        {
            original = File.ReadAllText(load.ConfigPath);
            root = JsonNode.Parse(original) as JsonObject
                ?? throw new JsonException("the config root is not a JSON object");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return Refuse(
                ShotSaveStatus.ConfigInvalid,
                $"Nothing was saved: the config at “{load.ConfigPath}” could not be read as JSON: {exception.Message}",
                shots);
        }

        if (root["shots"] is not JsonArray array)
        {
            return Refuse(
                ShotSaveStatus.ConfigInvalid,
                "Nothing was saved: the config has no shots array.",
                shots);
        }

        var added = new JsonObject
        {
            ["id"] = saved.Id,
            ["cameraId"] = saved.CameraId,
            ["name"] = saved.Name,
            ["panCounts"] = saved.PanCounts,
            ["tiltCounts"] = saved.TiltCounts,
            ["zoomCounts"] = saved.ZoomCounts,
        };
        if (saved.SizeKey is { } sizeKey)
        {
            added["size"] = sizeKey;
        }

        array.Add(added);

        var updated = root.ToJsonString(WriteOptions) + Environment.NewLine;
        if (!TryReplace(load.ConfigPath, updated, out var error))
        {
            return Refuse(
                ShotSaveStatus.WriteFailed,
                $"Nothing was saved: the config at “{load.ConfigPath}” could not be replaced: {error}",
                shots);
        }

        ShotConfig[] reloaded = [.. shots, saved];
        return new ShotSaveResult(
            ShotSaveStatus.Saved,
            $"Saved “{saved.Name}” on {camera.Name} at pan {saved.PanCounts} · " +
            $"tilt {saved.TiltCounts} · zoom {saved.ZoomCounts} counts.",
            saved,
            reloaded);
    }

    private static ShotSaveResult Refuse(
        ShotSaveStatus status,
        string message,
        IReadOnlyList<ShotConfig> shots) =>
        new(status, message, null, shots);

    private static string MakeId(string cameraId, string name, IReadOnlyList<ShotConfig> existing)
    {
        var slug = new string(name
            .ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : '-')
            .ToArray())
            .Trim('-');

        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        if (slug.Length == 0)
        {
            slug = "shot";
        }

        var baseId = $"{cameraId}-{slug}";
        var id = baseId;
        var suffix = 2;
        while (existing.Any(shot => string.Equals(shot.Id, id, StringComparison.Ordinal)))
        {
            id = $"{baseId}-{suffix}";
            suffix++;
        }

        return id;
    }

    private static bool TryReplace(string path, string text, out string error)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath) ?? Directory.GetCurrentDirectory();
        var temp = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            File.WriteAllText(temp, text, Utf8NoBom);
            File.Replace(temp, fullPath, destinationBackupFileName: null);
            error = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error = exception.Message;
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            catch (IOException)
            {
                // A temp file left behind is noise, not a failed save: the old config is intact.
            }
        }
    }
}
