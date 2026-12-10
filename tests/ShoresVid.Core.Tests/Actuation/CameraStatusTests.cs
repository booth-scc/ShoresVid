using ShoresVid.Core.Cameras;

namespace ShoresVid.Core.Tests.Actuation;

/// <summary>
/// The screen needs the camera link state without seeing a transport. These tests pin the one
/// public status seam: what it reports for a PTZ Camera, for a fixed source, and after an offline.
/// </summary>
public class CameraStatusTests
{
    [Fact]
    public void A_ptz_camera_reports_its_link_state_and_last_position()
    {
        var fixture = new GuardFixture();

        var status = fixture.Service.Status(GuardFixture.Cam1);

        Assert.Equal(GuardFixture.Cam1, status.CameraId);
        Assert.Equal(CameraConnectionState.Online, status.State);
        Assert.Equal(new CameraPosition(1000, 2000, 3000), status.LastPosition);
    }

    [Fact]
    public void An_offline_camera_reports_offline_and_keeps_the_last_known_position()
    {
        var fixture = new GuardFixture();
        fixture.Cam3Transport.State = CameraConnectionState.Offline;
        fixture.Cam3Transport.LastPosition = new CameraPosition(500, 600, 700);

        var status = fixture.Service.Status(GuardFixture.Cam3);

        Assert.Equal(CameraConnectionState.Offline, status.State);
        Assert.Equal(new CameraPosition(500, 600, 700), status.LastPosition);
    }

    [Fact]
    public void A_fixed_source_has_no_control_link_and_no_position()
    {
        var fixture = new GuardFixture();

        var status = fixture.Service.Status(GuardFixture.Maki);

        Assert.Equal(GuardFixture.Maki, status.CameraId);
        Assert.Null(status.State);
        Assert.Null(status.LastPosition);
        Assert.False(status.HasControlLink);
    }

    [Fact]
    public void An_unknown_camera_id_is_not_a_control_link()
    {
        var fixture = new GuardFixture();

        var status = fixture.Service.Status("cam-9");

        Assert.Null(status.State);
        Assert.False(status.HasControlLink);
    }
}
