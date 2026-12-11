using System.Diagnostics;
using System.Globalization;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Diagnostics;

/// <summary>Pure parsing / formatting for CPU and GPU telemetry (no Windows calls, unit-tested).</summary>
public static class TelemetryFormat
{
    /// <summary>Parses the first GPU line of nvidia-smi csv output, e.g. "61, 1530, 42.17" or "45, 210, [N/A]".</summary>
    public static GpuTelemetry? ParseNvidiaSmi(string? output)
    {
        var line = output?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        var parts = line.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length < 3)
        {
            return null;
        }

        static double? Num(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

        var telemetry = new GpuTelemetry(Num(parts[0]), Num(parts[1]), Num(parts[2]));
        return telemetry.TemperatureC is null && telemetry.GraphicsClockMhz is null && telemetry.PowerWatts is null ? null : telemetry;
    }

    public static string Ghz(double mhz) => (mhz / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " GHz";

    /// <summary>"2.85 GHz (89% xung gốc 3.20 GHz)".</summary>
    public static string FormatCpu(double? effectiveMhz, double? baseMhz)
    {
        if (effectiveMhz is null)
        {
            return "—";
        }

        return baseMhz is > 0
            ? $"{Ghz(effectiveMhz.Value)} ({effectiveMhz.Value / baseMhz.Value * 100:0}% xung gốc {Ghz(baseMhz.Value)})"
            : Ghz(effectiveMhz.Value);
    }

    /// <summary>"61°C · 1530 MHz · 42 W" (missing parts omitted).</summary>
    public static string FormatGpu(GpuTelemetry? gpu, string note)
    {
        if (gpu is null)
        {
            return string.IsNullOrEmpty(note) ? "—" : note;
        }

        var parts = new List<string>();
        if (gpu.TemperatureC is not null)
        {
            parts.Add($"{gpu.TemperatureC:0}°C");
        }

        if (gpu.GraphicsClockMhz is not null)
        {
            parts.Add($"{gpu.GraphicsClockMhz:0} MHz");
        }

        if (gpu.PowerWatts is not null)
        {
            parts.Add($"{gpu.PowerWatts:0} W");
        }

        return parts.Count == 0 ? "—" : string.Join(" · ", parts);
    }

    public static string DescribeLoadTest(CpuLoadTestResult r) =>
        $"Xung CPU khi tải {r.Samples} mẫu: cao nhất {Ghz(r.PeakMhz)}, trung bình {Ghz(r.AverageMhz)} (xung gốc {Ghz(r.BaseMhz)})"
        + (r.BoostLooksDisabled
            ? " → Turbo Boost đang TẮT (chế độ Siêu mát có hiệu lực)."
            : " → Turbo Boost đang BẬT.");
}

/// <summary>
/// Short all-core load test: busy threads for <c>duration</c> while sampling the real clock, then stops them.
/// Shows whether the CPU reaches its boost clock (or that "Siêu mát" keeps it at base clock).
/// </summary>
public static class CpuLoadProbe
{
    public static Task<CpuLoadTestResult?> RunAsync(INativeSystem native, TimeSpan duration, CancellationToken cancellationToken = default) =>
        Task.Run(() => Run(native, duration, Environment.ProcessorCount, cancellationToken), cancellationToken);

    public static CpuLoadTestResult? Run(INativeSystem native, TimeSpan duration, int workerCount, CancellationToken cancellationToken = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var workers = Enumerable.Range(0, Math.Max(1, workerCount))
            .Select(_ => new Thread(() => Spin(stop.Token)) { IsBackground = true, Priority = ThreadPriority.BelowNormal })
            .ToList();
        var samples = new List<CpuClockReading>();
        try
        {
            workers.ForEach(w => w.Start());
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < duration && !cancellationToken.IsCancellationRequested)
            {
                var reading = native.SampleCpuClock();
                if (reading is null)
                {
                    break;
                }

                samples.Add(reading);
            }
        }
        finally
        {
            stop.Cancel();
            workers.ForEach(w => w.Join(TimeSpan.FromSeconds(2)));
        }

        return samples.Count == 0
            ? null
            : new CpuLoadTestResult(samples.Max(s => s.EffectiveMhz), samples.Average(s => s.EffectiveMhz), samples[0].BaseMhz, samples.Count);
    }

    private static void Spin(CancellationToken token)
    {
        double x = 1.0001;
        while (!token.IsCancellationRequested)
        {
            for (var i = 0; i < 50_000; i++)
            {
                x = x * 1.0000001 % 7.0 + 1.0;
            }
        }

        GC.KeepAlive(x);
    }
}
