using System.Text.Json.Nodes;
using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Tests;

public class ConfigValidationTests
{
    [Fact]
    public void A_missing_config_file_names_the_path_and_the_fix()
    {
        using var fixture = new ConfigFixture();
        var missing = Path.Combine(fixture.Root, "absent.json");

        var result = ConfigLoader.Load(missing);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.FileMissing);
        Assert.Contains(missing, error.Message);
        Assert.Contains("--config", error.Message);
    }

    [Fact]
    public void Malformed_json_is_reported_as_a_json_error()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig("{ \"schemaVersion\": 1, ");

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.JsonInvalid);
        Assert.Contains("JSON", error.Message);
        Assert.Contains(fixture.ConfigPath, error.Message);
    }

    [Fact]
    public void An_unreadable_config_file_is_named_rather_than_thrown()
    {
        using var fixture = new ConfigFixture();
        using var locked = new FileStream(
            fixture.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        Single(result, ConfigErrorCodes.FileUnreadable);
    }

    [Fact]
    public void The_wrong_schema_version_is_rejected_with_the_supported_version()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["schemaVersion"] = 2));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.SchemaVersion);
        Assert.Contains("schemaVersion", error.Message);
        Assert.Contains("1", error.Message);
    }

    [Fact]
    public void A_missing_required_field_names_the_json_path()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["cameras"]![0]!.AsObject().Remove("ndiName")));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.FieldMissing);
        Assert.Contains("cameras[0].ndiName", error.Message);
    }

    [Fact]
    public void A_missing_section_is_named_rather_than_defaulted()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root.Remove("switcher")));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.FieldMissing);
        Assert.Contains("switcher", error.Message);
    }

    [Fact]
    public void A_duplicate_camera_id_is_rejected_and_names_both_entries()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["cameras"]![1]!["id"] = "cam-1"));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.CameraIdDuplicate);
        Assert.Contains("cam-1", error.Message);
    }

    [Fact]
    public void A_duplicate_switcher_input_is_rejected()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["cameras"]![1]!["switcherInput"] = 1));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.SwitcherInputDuplicate);
        Assert.Contains("1", error.Message);
    }

    [Fact]
    public void An_invalid_switcher_host_is_rejected()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["switcher"]!["host"] = "http://192.168.10.159"));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.SwitcherHostInvalid);
        Assert.Contains("switcher.host", error.Message);
        Assert.Contains("http://192.168.10.159", error.Message);
    }

    [Fact]
    public void An_invalid_camera_host_names_the_camera()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["cameras"]![0]!["host"] = "192.168.10"));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.CameraHostInvalid);
        Assert.Contains("cameras[0].host", error.Message);
    }

    [Fact]
    public void An_invalid_switcher_port_is_rejected()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["switcher"]!["port"] = 70000));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.SwitcherPortInvalid);
        Assert.Contains("70000", error.Message);
    }

    [Fact]
    public void An_invalid_camera_kind_is_rejected()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["cameras"]![0]!["kind"] = "robot"));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.CameraKindInvalid);
        Assert.Contains("ptz", error.Message);
        Assert.Contains("fixed", error.Message);
    }

    [Fact]
    public void A_non_positive_switcher_input_is_rejected()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["cameras"]![0]!["switcherInput"] = 0));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        Single(result, ConfigErrorCodes.SwitcherInputInvalid);
    }

    [Fact]
    public void A_shot_that_references_a_missing_camera_is_rejected()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["shots"]![0]!["cameraId"] = "cam-9"));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.ShotCameraUnknown);
        Assert.Contains("cam-9", error.Message);
    }

    [Fact]
    public void A_shot_on_a_fixed_camera_is_rejected_and_says_why()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["shots"]![1]!["cameraId"] = "cam-2s"));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.ShotCameraNotPtz);
        Assert.Contains("cam-2s", error.Message);
        Assert.Contains("fixed", error.Message);
    }

    [Fact]
    public void A_duplicate_shot_id_is_rejected()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["shots"]![1]!["id"] = "cam-1-wide"));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.ShotIdDuplicate);
        Assert.Contains("cam-1-wide", error.Message);
    }

    [Fact]
    public void An_invalid_shot_size_is_rejected_by_name_and_lists_the_three_sizes()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["shots"]![0]!["size"] = "head"));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.ShotSizeInvalid);
        Assert.Contains("shots[0].size", error.Message);
        Assert.Contains("head", error.Message);
        Assert.Contains("full", error.Message);
        Assert.Contains("waist", error.Message);
        Assert.Contains("close", error.Message);
    }

    [Theory]
    [InlineData("full", ShotSize.Full)]
    [InlineData("waist", ShotSize.Waist)]
    [InlineData("close", ShotSize.Close)]
    public void Each_documented_shot_size_loads(string text, ShotSize expected)
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["shots"]![0]!["size"] = text));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.True(result.IsValid, result.DescribeErrors());
        Assert.Equal(expected, result.Config!.Shots[0].Size);
    }

    [Fact]
    public void A_preview_bandwidth_outside_zero_to_one_hundred_is_rejected()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["previews"]!["bandwidth"] = 101));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.PreviewsBandwidthInvalid);
        Assert.Contains("0", error.Message);
        Assert.Contains("100", error.Message);
    }

    [Fact]
    public void An_unknown_logging_level_is_rejected_and_lists_the_levels()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(Mutate(root => root["logging"]!["level"] = "verbose"));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.LoggingLevelInvalid);
        Assert.Contains("Debug", error.Message);
        Assert.Contains("Information", error.Message);
    }

    [Fact]
    public void A_missing_calibration_file_is_rejected_with_its_resolved_path()
    {
        using var fixture = new ConfigFixture();
        File.Delete(fixture.CalibrationPath);

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.CalibrationMissing);
        Assert.Contains(fixture.CalibrationPath, error.Message);
    }

    [Fact]
    public void A_calibration_file_with_the_wrong_shape_is_rejected()
    {
        using var fixture = new ConfigFixture();
        File.WriteAllText(fixture.CalibrationPath, """{ "schemaVersion": 1 }""");

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.False(result.IsValid);
        var error = Single(result, ConfigErrorCodes.CalibrationInvalid);
        Assert.Contains(fixture.CalibrationPath, error.Message);
    }

    private static ConfigError Single(ConfigLoadResult result, string code) =>
        Assert.Single(result.Errors, e => e.Code == code);

    private static string Mutate(Action<JsonObject> mutate)
    {
        var root = JsonNode.Parse(ConfigFixture.ValidJson)!.AsObject();
        mutate(root);
        return root.ToJsonString();
    }
}
