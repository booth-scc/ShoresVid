using System.Runtime.InteropServices;

namespace ShoresVid.Core.Previews;

/// <summary>
/// The NDI 6 C structs we pass across the P/Invoke boundary, in the SDK's declared field order.
/// These are internal and pinned by tests: a field added, removed or reordered here is an ABI
/// break, not a refactor. <see cref="NdiRecvCreateV3"/> and <see cref="NdiVideoFrame"/> are the
/// ones a live stream actually decodes, so their layout is what would turn a mismatch into
/// garbage pixels rather than an exception.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NdiSource
{
    public IntPtr NdiName;
    public IntPtr UrlAddress;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NdiFindCreate
{
    [MarshalAs(UnmanagedType.U1)]
    public bool ShowLocalSources;

    public IntPtr Groups;
    public IntPtr ExtraIps;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NdiRecvCreateV3
{
    public NdiSource SourceToConnectTo;
    public int ColorFormat;
    public int Bandwidth;

    [MarshalAs(UnmanagedType.U1)]
    public bool AllowVideoFields;

    public IntPtr RecvName;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NdiVideoFrame
{
    public int Xres;
    public int Yres;
    public int FourCC;
    public int FrameRateN;
    public int FrameRateD;
    public float PictureAspectRatio;
    public int FrameFormatType;
    public long Timecode;
    public IntPtr Data;
    public int LineStride;
    public IntPtr Metadata;
    public long Timestamp;
}
