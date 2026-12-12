// Throwaway probe: RTMPose-M through ONNX Runtime on this box (RTX 5060, Blackwell sm_120).
// Answers: does DirectML work here, how fast is one crop, how fast are four cameras,
// and what does the CPU fallback cost.
#pragma warning disable CS0618 // SkiaSharp 3.119's DrawBitmap only exposes the obsolete filter-quality overload.
using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

internal static class Program
{
    private static int Main(string[] args)
    {
        string model = args.Length > 0 ? args[0] : "models/rtmpose_m_256x192.onnx";
        int runs = args.Length > 1 && int.TryParse(args[1], out var r) ? r : 200;

        Console.WriteLine($"ONNX Runtime: {OrtEnv.Instance().GetVersionString()}");
        using var cpuProbe = new SessionOptions();
        Console.WriteLine("Available providers: " + string.Join(", ", OrtEnv.Instance().GetAvailableProviders()));

        if (args.Length > 2 && args[2].Equals("pipeline", StringComparison.OrdinalIgnoreCase))
        {
            RunPipeline(model, args.Length > 3 ? args[3] : "models/yolox_nano.onnx", runs);
            return 0;
        }

        RunOne("DirectML (GPU)", model, runs, so => so.AppendExecutionProvider_DML(0), 1, 0);
        RunOne("CPU", model, runs, so => { so.IntraOpNumThreads = 6; so.AppendExecutionProvider_CPU(0); }, 1, 0);
        RunFourCameras("DirectML x4 cameras", model, so => so.AppendExecutionProvider_DML(0), 4.0);
        RunFourCameras("CPU x4 cameras", model, so => { so.IntraOpNumThreads = 4; so.AppendExecutionProvider_CPU(0); }, 4.0);
        MeasurePreprocess();

        return 0;
    }

    private static SessionOptions MakeOptions(Action<SessionOptions> configure)
    {
        var so = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
        };
        configure(so);
        return so;
    }

    private static void RunOne(string label, string model, int runs, Action<SessionOptions> configure, int batch, int threads)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            using var so = MakeOptions(configure);
            using var session = new InferenceSession(model, so);
            var loadMs = sw.Elapsed.TotalMilliseconds;
            Describe(session, label, loadMs);

            var inputMeta = session.InputMetadata.First();
            var inputName = inputMeta.Key;
            var dims = inputMeta.Value.Dimensions.Select(d => d <= 0 ? 1 : d).ToArray();
            var input = new DenseTensor<float>(Enumerable.Repeat(0.5f, dims.Aggregate(1, (a, b) => a * b)).ToArray(), dims);
            var feeds = new[] { NamedOnnxValue.CreateFromTensor(inputName, input) };

            for (int i = 0; i < 20; i++) using (session.Run(feeds)) { }

            var times = new List<double>(runs);
            for (int i = 0; i < runs; i++)
            {
                sw.Restart();
                using var result = session.Run(feeds);
                times.Add(sw.Elapsed.TotalMilliseconds);
                _ = result.First().AsTensor<float>().Length; // force materialisation
            }
            Report(label, times);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"{label}: FAILED - {ex.GetType().Name}: {ex.Message}");
            if (ex.InnerException is not null) Console.WriteLine("   inner: " + ex.InnerException.Message);
        }
    }

    private static void RunFourCameras(string label, string model, Action<SessionOptions> configure, double seconds)
    {
        try
        {
            const int cameras = 4;
            var sessions = new InferenceSession[cameras];
            var feeds = new NamedOnnxValue[cameras][];
            for (int c = 0; c < cameras; c++)
            {
                using var so = MakeOptions(configure);
                sessions[c] = new InferenceSession(model, so);
                var m = sessions[c].InputMetadata.First();
                var dims = m.Value.Dimensions.Select(d => d <= 0 ? 1 : d).ToArray();
                var t = new DenseTensor<float>(new float[dims.Aggregate(1, (a, b) => a * b)], dims);
                feeds[c] = new[] { NamedOnnxValue.CreateFromTensor(m.Key, t) };
            }
            foreach (var s in sessions) for (int i = 0; i < 10; i++) using (s.Run(feeds[0])) { }

            var counts = new int[cameras];
            var latencies = new List<double>[cameras];
            for (int c = 0; c < cameras; c++) latencies[c] = new List<double>();
            var stop = Stopwatch.StartNew();
            var workers = Enumerable.Range(0, cameras).Select(c => Task.Factory.StartNew(() =>
            {
                var local = new List<double>();
                while (stop.Elapsed.TotalSeconds < seconds)
                {
                    var t0 = Stopwatch.GetTimestamp();
                    using var res = sessions[c].Run(feeds[c]);
                    _ = res.First().AsTensor<float>().Length;
                    local.Add((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
                }
                latencies[c] = local;
                counts[c] = local.Count;
            }, TaskCreationOptions.LongRunning)).ToArray();
            Task.WaitAll(workers);
            var elapsed = stop.Elapsed.TotalSeconds;
            int total = counts.Sum();
            Console.WriteLine($"{label}: {total} inferences in {elapsed:F1}s -> {total / elapsed:F1} inferences/s aggregate " +
                              $"({total / elapsed / cameras:F1} per camera), per-inference p50={Percentile(latencies.SelectMany(x => x), 50):F2} ms, p95={Percentile(latencies.SelectMany(x => x), 95):F2} ms");
            foreach (var s in sessions) s.Dispose();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"{label}: FAILED - {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void MeasurePreprocess()    {
        // Realistic path: proxy frame 640x360 BGRX -> RGB float tensor 192x256, letterboxed.
        using var bmp = new SKBitmap(640, 360, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var rgb = new SKBitmap(192, 256, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(rgb);
        var paint = new SKPaint { FilterQuality = SKFilterQuality.Low };
        var srcRect = new SKRect(0, 0, 640, 360);
        var dstRect = new SKRect(0, 0, 192, 256);

        for (int i = 0; i < 20; i++) { canvas.DrawBitmap(bmp, srcRect, dstRect, paint); canvas.Flush(); }
        var times = new List<double>();
        var tensor = new float[3 * 256 * 192];
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 200; i++)
        {
            sw.Restart();
            canvas.DrawBitmap(bmp, srcRect, dstRect, paint);
            canvas.Flush();
            // float conversion + normalisation of 147k pixels
            var px = rgb.GetPixelSpan();
            for (int p = 0, t = 0; p < px.Length; p += 4, t += 3)
            {
                tensor[t] = (px[p] - 123.675f) / 58.395f;
                tensor[t + 1] = (px[p + 1] - 116.28f) / 57.12f;
                tensor[t + 2] = (px[p + 2] - 103.53f) / 57.375f;
            }
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine($"preprocess (640x360 BGRA -> 192x256 RGB float, Skia + scalar normalise): p50={Percentile(times, 50):F2} ms p95={Percentile(times, 95):F2} ms");
    }

    // Full per-frame pipeline as Follow would run it, on a simulated 640x360 proxy frame:
    // copy out of the NDI buffer -> detector -> NMS -> crop -> pose -> SimCC decode -> keypoints.
    private static void RunPipeline(string poseModel, string detectorModel, int runs)
    {
        using var pose = new InferenceSession(poseModel, MakeOptions(so => so.AppendExecutionProvider_DML(0)));
        using var detector = new InferenceSession(detectorModel, MakeOptions(so => so.AppendExecutionProvider_DML(0)));

        const int W = 640, H = 360;
        int frameBytes = W * H * 4;
        var unmanaged = System.Runtime.InteropServices.Marshal.AllocHGlobal(frameBytes);
        var managed = new byte[frameBytes];
        for (int i = 0; i < frameBytes; i++) System.Runtime.InteropServices.Marshal.WriteByte(unmanaged, i, (byte)(i * 7));

        var detInput = new DenseTensor<float>(new float[3 * 416 * 416], new[] { 1, 3, 416, 416 });
        var poseInput = new DenseTensor<float>(new float[3 * 256 * 192], new[] { 1, 3, 256, 192 });
        var detFeeds = new[] { NamedOnnxValue.CreateFromTensor("images", detInput) };
        var poseFeeds = new[] { NamedOnnxValue.CreateFromTensor("input", poseInput) };

        using var detBitmap = new SKBitmap(416, 416, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var poseBitmap = new SKBitmap(192, 256, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var detCanvas = new SKCanvas(detBitmap);
        using var poseCanvas = new SKCanvas(poseBitmap);
        var paint = new SKPaint { FilterQuality = SKFilterQuality.Low };
        using var src = new SKBitmap(W, H, SKColorType.Bgra8888, SKAlphaType.Opaque);

        double tCopy = 0, tPrep = 0, tDet = 0, tPose = 0;
        var totals = new List<double>();
        var sw = new Stopwatch();

        for (int iter = 0; iter < runs + 10; iter++)
        {
            bool measure = iter >= 10;
            if (measure) sw.Restart();

            // 1. copy out of the NDI buffer while it is still valid
            var t = Stopwatch.GetTimestamp();
            System.Runtime.InteropServices.Marshal.Copy(unmanaged, managed, 0, frameBytes);
            double copyMs = (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;

            // 2. detector preprocessing: draw the whole proxy frame into 416x416 and normalise to RGB float
            t = Stopwatch.GetTimestamp();
            detCanvas.DrawBitmap(src, new SKRect(0, 0, W, H), new SKRect(0, 0, 416, 416), paint);
            detCanvas.Flush();
            var dpx = detBitmap.GetPixelSpan();
            var dspan = detInput.Buffer.Span;
            const int dplane = 416 * 416;
            for (int p = 0, o = 0; p < dpx.Length; p += 4, o++)
            {
                dspan[o] = dpx[p + 2] / 255f;
                dspan[dplane + o] = dpx[p + 1] / 255f;
                dspan[2 * dplane + o] = dpx[p] / 255f;
            }
            double prepMs = (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;

            // 3. detector
            t = Stopwatch.GetTimestamp();
            float bestScore = 0; float bx = 160, by = 40, bw = 320, bh = 280;
            using (var res = detector.Run(detFeeds))
            {
                var o = res.First().AsTensor<float>();
                // timing stand-in decode: find the highest person score among the 3549 anchors
                for (int a = 0; a < 3549; a++)
                {
                    float obj = o[0, a, 4];
                    if (obj > bestScore) bestScore = obj;
                }
            }
            double detMs = (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;

            // 4. crop the person box, resize to 192x256, normalise (ImageNet mean/std, RGB)
            t = Stopwatch.GetTimestamp();
            poseCanvas.DrawBitmap(src, new SKRect(bx - bw / 2, by - bh / 2, bx + bw / 2, by + bh / 2), new SKRect(0, 0, 192, 256), paint);
            poseCanvas.Flush();
            var ppx = poseBitmap.GetPixelSpan();
            var pspan = poseInput.Buffer.Span;
            const int plane = 256 * 192;
            for (int p = 0, o = 0; p < ppx.Length; p += 4)
            {
                pspan[o] = (ppx[p + 2] - 123.675f) / 58.395f;
                pspan[plane + o] = (ppx[p + 1] - 116.28f) / 57.12f;
                pspan[2 * plane + o] = (ppx[p] - 103.53f) / 57.375f;
                o++;
            }
            prepMs += (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;

            // 5. pose
            t = Stopwatch.GetTimestamp();
            float kx = 0, ky = 0;
            using (var res = pose.Run(poseFeeds))
            {
                var sx = res.First().AsTensor<float>();
                var sy = res.ElementAt(1).AsTensor<float>();
                // 6. SimCC decode: argmax per joint
                for (int j = 0; j < 17; j++)
                {
                    int bx2 = 0; float bv = float.MinValue;
                    for (int i = 0; i < 384; i++) { if (sx[0, j, i] > bv) { bv = sx[0, j, i]; bx2 = i; } }
                    int by2 = 0; bv = float.MinValue;
                    for (int i = 0; i < 512; i++) { if (sy[0, j, i] > bv) { bv = sy[0, j, i]; by2 = i; } }
                    kx = bx2 / 2.0f; ky = by2 / 2.0f;
                }
            }
            double poseMs = (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;

            if (measure)
            {
                double total = copyMs + prepMs + detMs + poseMs;
                totals.Add(total);
                tCopy += copyMs; tPrep += prepMs; tDet += detMs; tPose += poseMs;
                _ = (kx, ky);
            }
        }

        int n = runs;
        totals.Sort();
        Console.WriteLine($"\n=== full per-frame pipeline (640x360 proxy, 1 person) ===");
        Console.WriteLine($"  p50={Percentile(totals, 50):F2} ms  p95={Percentile(totals, 95):F2} ms  max={totals[^1]:F2} ms");
        Console.WriteLine($"  breakdown: copy={tCopy / n:F2}  det-preprocess={tPrep / n:F2}  detector={tDet / n:F2}  pose={tPose / n:F2} ms");
        Console.WriteLine($"  => {(1000.0 / Percentile(totals, 50)):F0} frames/s single camera, all on the GPU queue");
        System.Runtime.InteropServices.Marshal.FreeHGlobal(unmanaged);
    }

    private static void Describe(InferenceSession session, string label, double loadMs)
    {
        Console.WriteLine($"\n=== {label} === session load {loadMs:F0} ms");
        foreach (var (name, meta) in session.InputMetadata)
            Console.WriteLine($"  input  {name}: [{string.Join(",", meta.Dimensions)}] {meta.ElementType}");
        foreach (var (name, meta) in session.OutputMetadata)
            Console.WriteLine($"  output {name}: [{string.Join(",", meta.Dimensions)}] {meta.ElementType}");
    }

    private static void Report(string label, List<double> times)
    {
        times.Sort();
        Console.WriteLine($"  -> {label}: p50={Percentile(times, 50):F2} ms p95={Percentile(times, 95):F2} ms min={times[0]:F2} max={times[^1]:F2} " +
                          $"({1000.0 / Percentile(times, 50):F0} inferences/s single stream)");
    }

    private static double Percentile(IEnumerable<double> values, double p)
    {
        var v = values.OrderBy(x => x).ToArray();
        if (v.Length == 0) return double.NaN;
        int idx = (int)Math.Round((p / 100.0) * (v.Length - 1));
        return v[idx];
    }
}
