using System.Diagnostics;
using System.Globalization;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Diagnostics;

/// <summary>Pure parsing / formatting for CPU and GPU telemetry (no Windows calls, unit-tested).</summary>
public static class TelemetryFormat
{
    /// <summary>Converts ACPI tenths-of-Kelvin temperature into Celsius when within a plausible CPU sensor range (20..115 °C).</summary>
    public static double? KelvinTenthsToCelsius(ulong rawTenthsKelvin)
    {
        if (rawTenthsKelvin == 0)
        {
            return null;
        }

        var celsius = (rawTenthsKelvin / 10.0) - 273.15;
        return celsius is >= 20.0 and <= 115.0 ? celsius : null;
    }

    public static bool TryParsePidFromGpuInstance(string? instanceName, out int pid)
    {
        pid = 0;
        if (string.IsNullOrWhiteSpace(instanceName))
        {
            return false;
        }

        const string prefix = "pid_";
        var idx = instanceName.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return false;
        }

        var start = idx + prefix.Length;
        var end = start;
        while (end < instanceName.Length && char.IsAsciiDigit(instanceName[end]))
        {
            end++;
        }

        return end > start && int.TryParse(instanceName[start..end], out pid) && pid > 0;
    }

    /// <summary>
    /// Parses the first GPU line of nvidia-smi csv output. Supports both the legacy 3-column format
    /// ("61, 1530, 42.17") and the extended 11-column format including throttle reason, PCIe link, utilization and VRAM.
    /// </summary>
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

        static int? IntNum(string s) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

        var temp = Num(parts[0]);
        var clock = Num(parts[1]);
        var power = Num(parts[2]);

        string? throttleReason = null;
        string? pcieSummary = null;
        var pcieMismatch = false;
        double? utilPct = null;
        double? vramUsed = null;
        double? vramTotal = null;

        if (parts.Length >= 4)
        {
            throttleReason = DecodeThrottleReasons(parts[3]);
        }

        if (parts.Length >= 9)
        {
            utilPct = Num(parts[8]);
        }

        if (parts.Length >= 8)
        {
            var curGen = IntNum(parts[4]);
            var maxGen = IntNum(parts[5]);
            var curWidth = IntNum(parts[6]);
            var maxWidth = IntNum(parts[7]);
            if (curGen is > 0 && maxGen is > 0 && curWidth is > 0 && maxWidth is > 0)
            {
                pcieSummary = $"PCIe Gen{curGen} x{curWidth} (tối đa Gen{maxGen} x{maxWidth})";
                // Only flag width mismatch under non-idle load (>= 15% util, or when util unavailable) so Optimus
                // laptops dropping lanes at deep idle do not trigger false warnings; Gen only checked under >= 50% load.
                pcieMismatch = (utilPct is null or >= 15 && curWidth < maxWidth) || (utilPct is >= 50 && curGen < maxGen);
            }
        }

        if (parts.Length >= 11)
        {
            vramUsed = Num(parts[9]);
            vramTotal = Num(parts[10]);
        }

        var telemetry = new GpuTelemetry(temp, clock, power, throttleReason, pcieSummary, pcieMismatch, utilPct, vramUsed, vramTotal);
        return telemetry.TemperatureC is null && telemetry.GraphicsClockMhz is null && telemetry.PowerWatts is null ? null : telemetry;
    }

    /// <summary>Decodes NVML clocks_throttle_reasons.active hex bitmask into actionable Vietnamese throttle reasons.</summary>
    public static string? DecodeThrottleReasons(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var s = raw.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            s = s[2..];
        }

        if (!ulong.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var mask))
        {
            return null;
        }

        var reasons = new List<string>();
        if ((mask & 0x0000000000000060UL) != 0) // SwThermalSlowdown (0x20) | HwThermalSlowdown (0x40)
        {
            reasons.Add("Quá nhiệt (Thermal)");
        }

        if ((mask & 0x0000000000000004UL) != 0) // SwPowerCap
        {
            reasons.Add("Giới hạn điện (Power Cap)");
        }

        if ((mask & 0x0000000000000080UL) != 0) // HwPowerBrakeSlowdown
        {
            reasons.Add("Nguồn cấp yếu (Power Brake)");
        }

        if ((mask & 0x0000000000000008UL) != 0 && reasons.Count == 0) // HwSlowdown
        {
            reasons.Add("Hạ xung phần cứng (HW Slowdown)");
        }

        return reasons.Count == 0 ? null : string.Join(", ", reasons);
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
