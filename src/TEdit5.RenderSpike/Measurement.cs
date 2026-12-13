using System;
using System.Diagnostics;

namespace TEdit5.RenderSpike;

// Measures CPU submission and spacing between draw callbacks, not GPU completion.
internal sealed class Measurement
{
    public static bool LongRun { get; set; }
    private const int Sweep = 210;
    private readonly int _warmup = LongRun ? 2 * Sweep : 30;
    private readonly double[] _submit = new double[LongRun ? 6 * Sweep : 180];
    private readonly double[] _interval = new double[LongRun ? 6 * Sweep : 180];
    private long _previous, _start, _allocated, _totalBytes;
    private TimeSpan _cpuStart;
    private long _sprites, _batches;
    private int _frame;
    // Retrace the same path during long comparisons so every run sees the same materials.
    public int Frame => _frame / Sweep % 2 == 0 ? _frame % Sweep : Sweep - 1 - _frame % Sweep;
    public bool Done => _frame >= _warmup + _submit.Length;

    public void Begin()
    {
        _allocated = GC.GetAllocatedBytesForCurrentThread();
        _start = Stopwatch.GetTimestamp();
    }

    public void End(string backend, int width, int height, int sprites, int batches)
    {
        long end = Stopwatch.GetTimestamp();
        if (Done) return;
        int i = _frame++ - _warmup;
        if (i == -1)
        {
            using var process = Process.GetCurrentProcess();
            _cpuStart = process.TotalProcessorTime;
        }
        if (i >= 0)
        {
            _interval[i] = Stopwatch.GetElapsedTime(_previous, _start).TotalMilliseconds;
            _submit[i] = Stopwatch.GetElapsedTime(_start, end).TotalMilliseconds;
            _totalBytes += GC.GetAllocatedBytesForCurrentThread() - _allocated;
            _sprites += sprites;
            _batches += batches;
        }
        _previous = _start;
        if (!Done) return;
        using var current = Process.GetCurrentProcess();
        double cpuMs = (current.TotalProcessorTime - _cpuStart).TotalMilliseconds;
        int n = _submit.Length;
        double elapsedMs = 0;
        int slow = 0;
        foreach (double ms in _interval)
        {
            elapsedMs += ms;
            if (ms > 1000d / 60) slow++;
        }
        Array.Sort(_submit);
        Array.Sort(_interval);
        int p95 = (int)Math.Ceiling(n * 0.95) - 1, p99 = (int)Math.Ceiling(n * 0.99) - 1;
        Console.WriteLine($"{backend} {width}x{height}, {n} frames, mean {_sprites / n} sprites / {_batches / n} batches");
        Console.WriteLine($"CPU submit p50/p95 {_submit[n / 2 - 1]:F2}/{_submit[p95]:F2} ms, " +
            $"draw interval p50/p95/p99 {_interval[n / 2 - 1]:F2}/{_interval[p95]:F2}/{_interval[p99]:F2} ms, " +
            $"{_totalBytes / n} managed bytes/submit");
        Console.WriteLine($"{n * 1000 / elapsedMs:F1} draws/s, {slow} intervals over 16.67 ms, " +
            $"{cpuMs / elapsedMs:F2} CPU cores, {current.WorkingSet64 / 1048576d:F1} MiB working set");
    }
}
