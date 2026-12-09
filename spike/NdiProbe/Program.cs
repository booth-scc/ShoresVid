// Throwaway probe: can we talk to the installed NDI 6 runtime by raw P/Invoke,
// what does it enumerate, and what geometry/format does the low-bandwidth stream deliver?
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal static class Ndi
{
    private const string Dll = "Processing.NDI.Lib.x64.dll";

    [StructLayout(LayoutKind.Sequential)]
    public struct Source
    {
        public IntPtr p_ndi_name;
        public IntPtr p_url_address;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FindCreate
    {
        [MarshalAs(UnmanagedType.U1)] public bool show_local_sources;
        public IntPtr p_groups;
        public IntPtr p_extra_ips;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RecvCreateV3
    {
        public Source source_to_connect_to;
        public int color_format;
        public int bandwidth;
        [MarshalAs(UnmanagedType.U1)] public bool allow_video_fields;
        public IntPtr p_ndi_recv_name;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VideoFrameV2
    {
        public int xres;
        public int yres;
        public int FourCC;
        public int frame_rate_N;
        public int frame_rate_D;
        public float picture_aspect_ratio;
        public int frame_format_type;
        public long timecode;
        public IntPtr p_data;
        public int line_stride_in_bytes;
        public IntPtr p_metadata;
        public long timestamp;
    }

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool NDIlib_initialize();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr NDIlib_find_create_v2(ref FindCreate create);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool NDIlib_find_wait_for_sources(IntPtr instance, uint timeoutMs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr NDIlib_find_get_current_sources(IntPtr instance, out uint noSources);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void NDIlib_find_destroy(IntPtr instance);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr NDIlib_recv_create_v3(ref RecvCreateV3 create);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int NDIlib_recv_capture_v3(IntPtr instance, out VideoFrameV2 video, IntPtr audio, IntPtr metadata, uint timeoutMs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void NDIlib_recv_free_video_v2(IntPtr instance, ref VideoFrameV2 video);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void NDIlib_recv_destroy(IntPtr instance);

    public static string? Utf8(IntPtr p) => p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p);

    public static string FourCC(int fourcc)
    {
        Span<byte> b = stackalloc byte[5];
        b[0] = (byte)(fourcc & 0xFF);
        b[1] = (byte)((fourcc >> 8) & 0xFF);
        b[2] = (byte)((fourcc >> 16) & 0xFF);
        b[3] = (byte)((fourcc >> 24) & 0xFF);
        return Encoding.ASCII.GetString(b[..4]);
    }
}

internal static class Program
{
    private static int Main(string[] args)
    {
        int captureSeconds = args.Length > 0 && int.TryParse(args[0], out var s) ? s : 5;
        uint timeoutMs = args.Length > 1 && uint.TryParse(args[1], out var t) ? t : 5000;
        int bandwidth = args.Length > 3 && int.TryParse(args[3], out var bw) ? bw : 0; // 0 = lowest, 100 = highest
        int colorFormat = args.Length > 4 && int.TryParse(args[4], out var cf) ? cf : 0; // 0 = BGRX_BGRA, 100 = fastest

        if (!Ndi.NDIlib_initialize())
        {
            Console.WriteLine("NDIlib_initialize failed");
            return 1;
        }
        Console.WriteLine($"NDI initialized. Runtime: {Environment.GetEnvironmentVariable("NDI_RUNTIME_DIR_V6")}");

        var findCreate = new Ndi.FindCreate { show_local_sources = true, p_groups = IntPtr.Zero, p_extra_ips = IntPtr.Zero };
        var find = Ndi.NDIlib_find_create_v2(ref findCreate);
        if (find == IntPtr.Zero) { Console.WriteLine("find_create failed"); return 1; }

        var sw = Stopwatch.StartNew();
        var found = Ndi.NDIlib_find_wait_for_sources(find, timeoutMs);
        var sourcesPtr = Ndi.NDIlib_find_get_current_sources(find, out var count);
        Console.WriteLine($"wait_for_sources={found} after {sw.ElapsedMilliseconds} ms; count={count}");

        var list = new List<(string Name, string? Url)>();
        for (int i = 0; i < count; i++)
        {
            var src = Marshal.PtrToStructure<Ndi.Source>(sourcesPtr + i * Marshal.SizeOf<Ndi.Source>());
            var name = Ndi.Utf8(src.p_ndi_name) ?? "";
            var url = Ndi.Utf8(src.p_url_address);
            list.Add((name, url));
            Console.WriteLine($"  [{i}] {name}   url={url}");
        }

        if (list.Count == 0)
        {
            Console.WriteLine("No NDI sources on the network right now; nothing to capture.");
            Ndi.NDIlib_find_destroy(find);
            return 2;
        }

        string target = args.Length > 2 ? args[2] : list[0].Name;
        var chosen = list.FirstOrDefault(x => x.Name.Contains(target, StringComparison.OrdinalIgnoreCase));
        if (chosen.Name is null) { Console.WriteLine($"target '{target}' not found"); return 2; }
        Console.WriteLine($"\nConnecting to '{chosen.Name}' with bandwidth={bandwidth}, color={colorFormat} ...");

        // bandwidth: 0 = lowest, 100 = highest. color_format: 0 = BGRX_BGRA, 1 = UYVY_BGRA, 100 = fastest, 101 = best
        var recvCreate = new Ndi.RecvCreateV3
        {
            source_to_connect_to = new Ndi.Source
            {
                p_ndi_name = Marshal.StringToCoTaskMemUTF8(chosen.Name),
                p_url_address = chosen.Url is null ? IntPtr.Zero : Marshal.StringToCoTaskMemUTF8(chosen.Url)
            },
            color_format = colorFormat,
            bandwidth = bandwidth,
            allow_video_fields = false,
            p_ndi_recv_name = Marshal.StringToCoTaskMemUTF8("ShoresVid NDI probe")
        };

        var recv = Ndi.NDIlib_recv_create_v3(ref recvCreate);
        if (recv == IntPtr.Zero) { Console.WriteLine("recv_create_v3 failed"); return 1; }

        var deadline = Stopwatch.StartNew();
        var arrival = new List<double>();
        var ages = new List<double>();
        int frames = 0, timeouts = 0;
        double firstFrameMs = -1, totalBytes = 0;
        var lastTs = 0L;
        var tsDeltas = new List<long>();
        var proc = Process.GetCurrentProcess();
        var cpu0 = proc.TotalProcessorTime;
        var wall0 = Stopwatch.GetTimestamp();

        while (deadline.Elapsed.TotalSeconds < captureSeconds)
        {
            var t0 = Stopwatch.GetTimestamp();
            int type = Ndi.NDIlib_recv_capture_v3(recv, out var vf, IntPtr.Zero, IntPtr.Zero, 1000);
            if (type == 1) // NDIlib_frame_type_video
            {
                double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                if (firstFrameMs < 0) firstFrameMs = deadline.Elapsed.TotalMilliseconds;
                arrival.Add(ms);
                frames++;
                if (frames > 2)
                {
                    // frame.timestamp is UTC 100 ns ticks (NDI docs, "timestamp" field)
                    double ageMs = (DateTime.UtcNow.Ticks - vf.timestamp) / 10000.0;
                    ages.Add(ageMs);
                }
                long bytes = (long)Math.Abs(vf.line_stride_in_bytes) * vf.yres;
                totalBytes += bytes;
                if (frames <= 5 || frames % 50 == 0)
                {
                    Console.WriteLine($"frame {frames,4}: {vf.xres}x{vf.yres} {Ndi.FourCC(vf.FourCC)} stride={vf.line_stride_in_bytes} fps={vf.frame_rate_N}/{vf.frame_rate_D} par={vf.picture_aspect_ratio:F3} fmt={vf.frame_format_type} ts={vf.timestamp} ({(bytes / 1024.0 / 1024.0):F2} MiB)");
                }
                if (lastTs != 0 && vf.timestamp > lastTs) { tsDeltas.Add(vf.timestamp - lastTs); }
                lastTs = vf.timestamp;
                Ndi.NDIlib_recv_free_video_v2(recv, ref vf);
            }
            else if (type == 0) { timeouts++; }
            else { Console.WriteLine($"frame type {type}"); }
        }

        Console.WriteLine($"\n--- {chosen.Name} / bandwidth={bandwidth} / color={colorFormat} / {captureSeconds}s ---");
        Console.WriteLine($"frames={frames} timeouts={timeouts} firstFrameAt={firstFrameMs:F0}ms");
        var cpuSeconds = (proc.TotalProcessorTime - cpu0).TotalSeconds;
        var wallSeconds = (Stopwatch.GetTimestamp() - wall0) / (double)Stopwatch.Frequency;
        Console.WriteLine($"process CPU while receiving: {cpuSeconds:F2} s CPU over {wallSeconds:F2} s wall = {100.0 * cpuSeconds / wallSeconds:F1}% of one core");
        if (frames > 0)
        {
            arrival.Sort();
            Console.WriteLine($"capture-call latency ms p50={arrival[arrival.Count / 2]:F2} p95={arrival[(int)(arrival.Count * 0.95)]:F2} max={arrival[^1]:F2}");
            tsDeltas.Sort();
            double medianDelta = tsDeltas.Count > 0 ? tsDeltas[tsDeltas.Count / 2] / 10000.0 : 0;
            Console.WriteLine($"median frame interval (source timestamp) = {medianDelta:F2} ms -> {(medianDelta > 0 ? 1000.0 / medianDelta : 0):F1} fps");
            Console.WriteLine($"avg unpacked frame {totalBytes / frames / 1024.0 / 1024.0:F2} MiB -> {totalBytes / captureSeconds / 1024.0 / 1024.0:F1} MiB/s of buffer traffic");
            if (ages.Count > 0)
            {
                ages.Sort();
                Console.WriteLine($"frame age at capture call (sender timestamp -> now, ms): p50={ages[ages.Count / 2]:F1} p95={ages[(int)(ages.Count * 0.95)]:F1} (includes encode+network+decode; clock skew between hosts included)");
            }
        }

        Ndi.NDIlib_recv_destroy(recv);
        Ndi.NDIlib_find_destroy(find);
        Console.Out.Flush();
        Environment.Exit(0);
        return 0;
    }
}
