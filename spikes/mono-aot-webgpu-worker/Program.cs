// SPIKE (engine-architecture/19) - throwaway. Not engine code.
// Stands in for "the Game": a tiny tick-driven loop called once per Frame by the host (ADR 0001),
// which reads a batched input buffer and writes a packed command stream, over blittable-only interop.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;

Console.WriteLine($"[cs] Main start. RID={RuntimeInformation.RuntimeIdentifier} " +
                  $"IsDynamicCodeCompiled={RuntimeFeature.IsDynamicCodeCompiled} IsDynamicCodeSupported={RuntimeFeature.IsDynamicCodeSupported}");

// Q1: timers and console in the worker, single-threaded.
var sw = Stopwatch.StartNew();
await Task.Delay(50);
Console.WriteLine($"[cs] Task.Delay(50) took {sw.ElapsedMilliseconds} ms");
int ticks = 0;
using (var timer = new Timer(_ => ticks++, null, 10, 10))
{
    await Task.Delay(105);
}
Console.WriteLine($"[cs] System.Threading.Timer(10ms) ticked {ticks} times in ~105 ms");
Host.Log("main-done");

public static partial class Host
{
    [JSImport("log", "host")] public static partial void Log(string s);
    [JSImport("report", "host")] public static partial void Report(double frames, double csFrameMsAvg, double events, double lockEvents, double yaw);
    [JSImport("canvasInfo", "gpu")] public static partial string CanvasInfo(JSObject canvas);
    [JSImport("submit", "gpu")] public static unsafe partial void Submit(int ptr, int len);
}

public static unsafe partial class Game
{
    const int InCap = 64 * 1024;
    const int OutCap = 2 * 1024 * 1024;
    const int LatCap = 65536;

    static byte* inBuf, outBuf;
    static float* lat; // 2 floats per sample: (now - eventTimeStamp), (now - mainHandlerTime)
    static int latN;
    static int W, H, N;
    static float[] ph = [], spd = [], rad = [], x = [], y = [], cr = [], cg = [], cb = [];
    static float t, yaw, px, py;
    static bool down;
    static long frames, evTotal, lockEvents;
    static double csTicks;

    [JSExport]
    public static int Init(JSObject canvas, int w, int h, int n)
    {
        // Q2: an OffscreenCanvas arrives in C# as a JSObject proxy; read it and hand it back to a JSImport.
        Host.Log($"canvas proxy: width={canvas.GetPropertyAsInt32("width")} height={canvas.GetPropertyAsInt32("height")} info={Host.CanvasInfo(canvas)}");
        W = w; H = h; N = n;
        inBuf = (byte*)NativeMemory.AlignedAlloc(InCap, 16);
        outBuf = (byte*)NativeMemory.AlignedAlloc(OutCap, 16);
        lat = (float*)NativeMemory.AlignedAlloc(LatCap * 2 * 4, 16);
        ph = new float[n]; spd = new float[n]; rad = new float[n]; x = new float[n]; y = new float[n];
        cr = new float[n]; cg = new float[n]; cb = new float[n];
        var rng = new Random(1234);
        for (int i = 0; i < n; i++)
        {
            ph[i] = (float)(rng.NextDouble() * 6.28318);
            spd[i] = 0.3f + (float)rng.NextDouble();
            rad[i] = 0.1f + (float)rng.NextDouble() * 0.85f;
            float hue = i / (float)n * 6f;
            cr[i] = Math.Clamp(MathF.Abs(hue - 3f) - 1f, 0f, 1f);
            cg[i] = Math.Clamp(2f - MathF.Abs(hue - 2f), 0f, 1f);
            cb[i] = Math.Clamp(2f - MathF.Abs(hue - 4f), 0f, 1f);
        }
        return 0;
    }

    [JSExport] public static int InPtr() => (int)inBuf;
    [JSExport] public static int InCapBytes() => InCap;
    [JSExport] public static int LatPtr() => (int)lat;
    [JSExport] public static int LatCount() => latN;
    [JSExport] public static void ResetStats() { latN = 0; frames = 0; evTotal = 0; csTicks = 0; }
    static int stallMs;
    [JSExport] public static void SetStall(int ms) => stallMs = ms;   // busy-spin once per 60 frames: stands in for a GC pause / long Frame
    [JSExport] public static double LockEvents() => lockEvents;
    [JSExport] public static double Yaw() => yaw;
    // Pure compute probe: how long N iterations of the per-instance update take, measured inside C#.
    [JSExport] public static double ComputeProbeMs(int iterations)
    {
        long t0 = Stopwatch.GetTimestamp();
        float acc = 0;
        for (int k = 0; k < iterations; k++)
            for (int i = 0; i < N; i++) acc += MathF.Cos(ph[i] + k) * rad[i] + MathF.Sin(spd[i] * k);
        x[0] += acc * 1e-30f; // keep it live
        return (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
    }

    // One Frame. Blittable arguments only: a time, an event count, and input already sitting in linear memory.
    [JSExport]
    public static void Frame(double nowEpochMs, int eventCount, double dtMs)
    {
        long t0 = Stopwatch.GetTimestamp();
        if (stallMs > 0 && frames % 60 == 59)
        {
            long end = t0 + stallMs * Stopwatch.Frequency / 1000;
            while (Stopwatch.GetTimestamp() < end) { }
        }
        double* hdr = (double*)inBuf;
        for (int i = 0; i < eventCount; i++)
        {
            double* e = hdr + 2 + i * 5;
            int kind = (int)e[0];
            if (latN < LatCap)
            {
                lat[latN * 2] = (float)(nowEpochMs - e[1]);
                lat[latN * 2 + 1] = (float)(nowEpochMs - e[2]);
                latN++;
            }
            switch (kind)
            {
                case 1: px = (float)e[3]; py = (float)e[4]; break;
                case 2: px = (float)e[3]; py = (float)e[4]; down = true; break;
                case 3: down = false; break;
                case 5: yaw += (float)e[3] * 0.01f; lockEvents++; break;
            }
        }
        evTotal += eventCount;

        t += (float)(dtMs / 1000.0);
        float pxn = px / W * 2f - 1f, pyn = 1f - py / H * 2f;
        byte* o = outBuf;
        *(uint*)o = 1; o += 4;                                  // Clear
        *(float*)o = 0.05f; *(float*)(o + 4) = 0.07f; *(float*)(o + 8) = 0.12f; *(float*)(o + 12) = 1f; o += 16;
        *(uint*)o = 5; o += 4;                                  // SetUniforms(aspect, time)
        *(float*)o = (float)W / H; *(float*)(o + 4) = t; o += 8;
        *(uint*)o = 2; o += 4;                                  // WriteInstances
        *(uint*)o = (uint)N; o += 4;
        float* f = (float*)o;
        for (int i = 0; i < N; i++)
        {
            float a = ph[i] + t * spd[i] + yaw;
            float tx = MathF.Cos(a) * rad[i], ty = MathF.Sin(a * 1.3f) * rad[i];
            if (down) { tx = tx * 0.3f + pxn * 0.7f; ty = ty * 0.3f + pyn * 0.7f; }
            x[i] += (tx - x[i]) * 0.1f; y[i] += (ty - y[i]) * 0.1f;
            f[0] = x[i]; f[1] = y[i]; f[2] = a; f[3] = 0.015f + 0.01f * rad[i];
            f[4] = cr[i]; f[5] = cg[i]; f[6] = cb[i]; f[7] = 1f;
            f += 8;
        }
        o = (byte*)f;
        *(uint*)o = 3; o += 4;                                  // Draw(vertexCount, instanceCount)
        *(uint*)o = 3; *(uint*)(o + 4) = (uint)N; o += 8;
        *(uint*)o = 4; o += 4;                                  // End
        int len = (int)(o - outBuf);

        csTicks += Stopwatch.GetTimestamp() - t0;
        Host.Submit((int)outBuf, len);
        frames++;
        if (frames % 120 == 0)
            Host.Report(frames, csTicks / Stopwatch.Frequency * 1000.0 / frames, evTotal, lockEvents, yaw);
    }
}
