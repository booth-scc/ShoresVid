using System.Runtime.InteropServices;
using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Previews;

/// <summary>
/// The structs are pinned to the NDI 6 C ABI. These expected sizes and offsets are read from the
/// NDI SDK's struct definitions on Windows x64, not recomputed from our declarations: a wrong
/// declaration must fail here rather than decode a live stream into garbage.
/// </summary>
public class NdiAbiTests
{
    [Fact]
    public void Ndi_source_is_two_pointers()
    {
        Assert.Equal(16, Marshal.SizeOf<NdiSource>());
        Assert.Equal(0, Offset<NdiSource>(nameof(NdiSource.NdiName)));
        Assert.Equal(8, Offset<NdiSource>(nameof(NdiSource.UrlAddress)));
    }

    [Fact]
    public void Find_create_is_a_one_byte_bool_then_two_pointers()
    {
        Assert.Equal(24, Marshal.SizeOf<NdiFindCreate>());
        Assert.Equal(0, Offset<NdiFindCreate>(nameof(NdiFindCreate.ShowLocalSources)));
        Assert.Equal(8, Offset<NdiFindCreate>(nameof(NdiFindCreate.Groups)));
        Assert.Equal(16, Offset<NdiFindCreate>(nameof(NdiFindCreate.ExtraIps)));
    }

    [Fact]
    public void Recv_create_v3_lays_out_source_color_bandwidth_bool_and_name()
    {
        Assert.Equal(40, Marshal.SizeOf<NdiRecvCreateV3>());
        Assert.Equal(0, Offset<NdiRecvCreateV3>(nameof(NdiRecvCreateV3.SourceToConnectTo)));
        Assert.Equal(16, Offset<NdiRecvCreateV3>(nameof(NdiRecvCreateV3.ColorFormat)));
        Assert.Equal(20, Offset<NdiRecvCreateV3>(nameof(NdiRecvCreateV3.Bandwidth)));
        Assert.Equal(24, Offset<NdiRecvCreateV3>(nameof(NdiRecvCreateV3.AllowVideoFields)));
        Assert.Equal(32, Offset<NdiRecvCreateV3>(nameof(NdiRecvCreateV3.RecvName)));
    }

    [Fact]
    public void Video_frame_v2_matches_the_documented_field_order()
    {
        Assert.Equal(72, Marshal.SizeOf<NdiVideoFrame>());
        Assert.Equal(0, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.Xres)));
        Assert.Equal(4, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.Yres)));
        Assert.Equal(8, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.FourCC)));
        Assert.Equal(12, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.FrameRateN)));
        Assert.Equal(16, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.FrameRateD)));
        Assert.Equal(20, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.PictureAspectRatio)));
        Assert.Equal(24, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.FrameFormatType)));
        Assert.Equal(32, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.Timecode)));
        Assert.Equal(40, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.Data)));
        Assert.Equal(48, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.LineStride)));
        Assert.Equal(56, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.Metadata)));
        Assert.Equal(64, Offset<NdiVideoFrame>(nameof(NdiVideoFrame.Timestamp)));
    }

    private static int Offset<T>(string field) where T : struct =>
        Marshal.OffsetOf<T>(field).ToInt32();
}
