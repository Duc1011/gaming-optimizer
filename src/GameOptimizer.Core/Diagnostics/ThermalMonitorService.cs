using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Diagnostics;

/// <summary>
/// Pure classification rules for CPU and GPU thermal throttling (100% anti-cheat safe, zero kernel drivers).
/// </summary>
public static class ThermalRules
{
    public static ThermalSnapshot Evaluate(
        CpuThermalSample? cpu,
        GpuTelemetry? gpu,
        bool turboDisabledByCoolPreset,
        double? peakCpuTempC,
        double? peakGpuTempC,
        int throttleEventCount,
        DateTime? lastThrottleAt,
        DateTime now)
    {
        var (cpuStatus, cpuReason) = EvaluateCpu(cpu, turboDisabledByCoolPreset);
        var (gpuStatus, gpuReason) = EvaluateGpu(gpu);
        var overall = (ThermalSeverity)Math.Max((int)cpuStatus, (int)gpuStatus);

        var nextPeakCpu = MaxOpt(peakCpuTempC, cpu?.TemperatureC);
        var nextPeakGpu = MaxOpt(peakGpuTempC, gpu?.TemperatureC);

        var headline = BuildHeadline(overall, cpuStatus, gpuStatus, cpu, gpu);
        var detail = BuildDetail(cpu, gpu, cpuReason, gpuReason, nextPeakCpu, nextPeakGpu, throttleEventCount);
        var advisory = BuildAdvisory(overall, cpuStatus, gpuStatus);

        return new ThermalSnapshot(
            SampledAt: now,
            OverallStatus: overall,
            CpuStatus: cpuStatus,
            GpuStatus: gpuStatus,
            CpuTempC: cpu?.TemperatureC,
            CpuClockMhz: cpu?.EffectiveMhz,
            CpuBaseMhz: cpu?.BaseMhz,
            CpuLoadPct: cpu?.LoadPercent,
            CpuPerfLimitPct: cpu?.PerformanceLimitPercent,
            CpuReason: cpuReason,
            GpuTempC: gpu?.TemperatureC,
            GpuClockMhz: gpu?.GraphicsClockMhz,
            GpuPowerWatts: gpu?.PowerWatts,
            GpuThrottleReason: gpu?.ThrottleReason,
            GpuReason: gpuReason,
            PeakCpuTempC: nextPeakCpu,
            PeakGpuTempC: nextPeakGpu,
            ThrottleEventCount: throttleEventCount,
            LastThrottleAt: lastThrottleAt,
            Headline: headline,
            Detail: detail,
            Advisory: advisory);
    }

    private static (ThermalSeverity Status, string Reason) EvaluateCpu(CpuThermalSample? cpu, bool turboDisabledByCoolPreset)
    {
        if (cpu is null)
        {
            return (ThermalSeverity.Normal, "Chưa đọc được cảm biến CPU");
        }

        var temp = cpu.TemperatureC;
        var limit = cpu.PerformanceLimitPercent;
        var load = cpu.LoadPercent;
        var perf = cpu.PerformancePercent;

        if (temp is >= 95.0)
        {
            return (ThermalSeverity.Throttling, $"CPU quá nhiệt ({temp:0}°C ≥ 95°C) — đang tự hạ xung");
        }

        if (temp is >= 88.0 && limit is < 95.0)
        {
            return (ThermalSeverity.Throttling, $"CPU nóng ({temp:0}°C) và bị giới hạn hiệu năng ({limit:0}%)");
        }

        if (load is >= 50.0 && limit is < 85.0)
        {
            return (ThermalSeverity.Throttling, $"CPU tải {load:0}% nhưng bị bóp xung xuống {limit:0}% (nhiệt / điện)");
        }

        if (load is >= 70.0 && perf is < 85.0 && !turboDisabledByCoolPreset)
        {
            return (ThermalSeverity.Throttling, $"CPU tải {load:0}% nhưng xung tụt dưới xung gốc ({perf:0}%)");
        }

        if (temp is >= 88.0)
        {
            return (ThermalSeverity.Warm, $"CPU đang nóng ({temp:0}°C)");
        }

        if (load is >= 50.0 && limit is < 95.0)
        {
            return (ThermalSeverity.Warm, $"CPU chạm ngưỡng giới hạn ({limit:0}%)");
        }

        if (temp is not null)
        {
            return (ThermalSeverity.Normal, $"CPU bình thường ({temp:0}°C)");
        }

        return cpu.EffectiveMhz is { } mhz
            ? (ThermalSeverity.Normal, $"CPU ổn định ({TelemetryFormat.Ghz(mhz)})")
            : (ThermalSeverity.Normal, "CPU ổn định");
    }

    private static (ThermalSeverity Status, string Reason) EvaluateGpu(GpuTelemetry? gpu)
    {
        if (gpu is null)
        {
            return (ThermalSeverity.Normal, "Không đọc GPU (đang dùng pin hoặc không có NVIDIA)");
        }

        var hasThermalThrottle = gpu.ThrottleReason?.Contains("Quá nhiệt", StringComparison.OrdinalIgnoreCase) == true;
        if (hasThermalThrottle || gpu.TemperatureC is >= 86.0)
        {
            var t = gpu.TemperatureC is { } c ? $"{c:0}°C" : "nhiệt cao";
            return (ThermalSeverity.Throttling, $"GPU đang bị bóp xung do quá nhiệt ({t})");
        }

        var hasPowerBrake = gpu.ThrottleReason?.Contains("Power Brake", StringComparison.OrdinalIgnoreCase) == true;
        var hasHwSlowdown = gpu.ThrottleReason?.Contains("HW Slowdown", StringComparison.OrdinalIgnoreCase) == true;
        if (gpu.TemperatureC is >= 80.0 || hasPowerBrake || hasHwSlowdown)
        {
            var parts = new List<string>();
            if (gpu.TemperatureC is { } c)
            {
                parts.Add($"{c:0}°C");
            }

            if (hasPowerBrake)
            {
                parts.Add("Nguồn cấp yếu");
            }
            else if (hasHwSlowdown)
            {
                parts.Add("HW Slowdown");
            }

            return (ThermalSeverity.Warm, $"GPU đang nóng / cận ngưỡng ({string.Join(" · ", parts)})");
        }

        return gpu.TemperatureC is { } okTemp
            ? (ThermalSeverity.Normal, $"GPU ổn định ({okTemp:0}°C)")
            : (ThermalSeverity.Normal, "GPU ổn định");
    }

    private static string BuildHeadline(
        ThermalSeverity overall,
        ThermalSeverity cpuStatus,
        ThermalSeverity gpuStatus,
        CpuThermalSample? cpu,
        GpuTelemetry? gpu)
    {
        var tags = new List<string>();
        if (cpu?.TemperatureC is { } ct)
        {
            tags.Add($"CPU {ct:0}°C");
        }
        else if (cpu?.EffectiveMhz is { } mhz)
        {
            tags.Add($"CPU {TelemetryFormat.Ghz(mhz)}");
        }

        if (gpu?.TemperatureC is { } gt)
        {
            tags.Add($"GPU {gt:0}°C");
        }

        var readings = tags.Count > 0 ? string.Join(" · ", tags) : "Chưa có cảm biến";
        return overall switch
        {
            ThermalSeverity.Throttling => cpuStatus == ThermalSeverity.Throttling && gpuStatus == ThermalSeverity.Throttling
                ? $"⚠ ĐANG BÓP XUNG CPU & GPU · {readings}"
                : cpuStatus == ThermalSeverity.Throttling
                    ? $"⚠ ĐANG BÓP XUNG CPU · {readings}"
                    : $"⚠ ĐANG BÓP XUNG GPU · {readings}",
            ThermalSeverity.Warm => $"Đang nóng · {readings}",
            _ => $"Ổn định · {readings}",
        };
    }

    private static string BuildDetail(
        CpuThermalSample? cpu,
        GpuTelemetry? gpu,
        string cpuReason,
        string gpuReason,
        double? peakCpu,
        double? peakGpu,
        int throttleCount)
    {
        var parts = new List<string>();

        if (cpu is not null)
        {
            var cpuBits = new List<string>();
            if (cpu.EffectiveMhz is { } mhz)
            {
                cpuBits.Add(TelemetryFormat.Ghz(mhz));
            }

            if (cpu.LoadPercent is { } load)
            {
                cpuBits.Add($"tải {load:0}%");
            }

            if (cpu.PerformanceLimitPercent is { } lim and < 100.0)
            {
                cpuBits.Add($"giới hạn {lim:0}%");
            }

            parts.Add(cpuBits.Count > 0 ? $"CPU: {string.Join(" · ", cpuBits)}" : cpuReason);
        }

        if (gpu is not null)
        {
            var gpuBits = new List<string>();
            if (gpu.GraphicsClockMhz is { } gc)
            {
                gpuBits.Add($"{gc:0} MHz");
            }

            if (gpu.PowerWatts is { } pw)
            {
                gpuBits.Add($"{pw:0} W");
            }

            parts.Add(gpuBits.Count > 0 ? $"GPU: {string.Join(" · ", gpuBits)}" : gpuReason);
        }

        var peaks = new List<string>();
        if (peakCpu is { } pc)
        {
            peaks.Add($"CPU max {pc:0}°C");
        }

        if (peakGpu is { } pg)
        {
            peaks.Add($"GPU max {pg:0}°C");
        }

        if (peaks.Count > 0)
        {
            parts.Add($"Đỉnh: {string.Join(" / ", peaks)}");
        }

        if (throttleCount > 0)
        {
            parts.Add($"Bóp xung: {throttleCount} lần");
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : "Đang theo dõi nhiệt độ và xung nhịp theo thời gian thực.";
    }

    private static string BuildAdvisory(ThermalSeverity overall, ThermalSeverity cpuStatus, ThermalSeverity gpuStatus)
    {
        if (overall == ThermalSeverity.Normal)
        {
            return "Chưa phát hiện hiện tượng tụt xung do quá nhiệt.";
        }

        var tips = new List<string>();
        if (cpuStatus >= ThermalSeverity.Warm)
        {
            tips.Add("thử chế độ Siêu mát (tắt Turbo Boost), kê cao máy / tăng tốc quạt");
        }

        if (gpuStatus >= ThermalSeverity.Warm)
        {
            tips.Add("kiểm tra keo tản nhiệt, vệ sinh khe gió hoặc undervolt GPU qua MSI Afterburner");
        }

        return (overall == ThermalSeverity.Throttling ? "Cảnh báo bóp xung: " : "Nhiệt độ cao: ")
            + string.Join("; ", tips) + ".";
    }

    private static double? MaxOpt(double? a, double? b) => (a, b) switch
    {
        (null, null) => null,
        (not null, null) => a,
        (null, not null) => b,
        (not null, not null) => Math.Max(a.Value, b.Value),
    };
}

/// <summary>
/// Periodic background monitor detecting sustained CPU/GPU overheating &amp; thermal throttling with
/// hysteresis (avoids 1-sample spike spam), alert cooldown, and laptop battery protection.
/// </summary>
public sealed class ThermalMonitorService : IDisposable
{
    private readonly INativeSystem _native;
    private readonly ILogSink _log;
    private readonly object _gate = new();

    private CancellationTokenSource? _cts;
    private double? _peakCpuTempC;
    private double? _peakGpuTempC;
    private int _consecutiveThrottleSamples;
    private int _throttleEventCount;
    private DateTime? _lastThrottleAt;
    private DateTime? _lastAlertRaisedAt;
    private bool _wasAlerted;

    public ThermalMonitorService(INativeSystem native, ILogSink log)
    {
        _native = native;
        _log = log;
    }

    public event EventHandler<ThermalSnapshot>? SnapshotUpdated;

    public event EventHandler<ThermalSnapshot>? ThrottleAlertRaised;

    public bool IsRunning { get; private set; }

    public bool Enabled { get; set; } = false;

    public bool IsLaptop { get; set; }

    public bool HasNvidiaGpu { get; set; }

    public bool TurboDisabledByCoolPreset { get; set; }

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    public int ConsecutiveSamplesForAlert { get; set; } = 2;

    public TimeSpan AlertCooldown { get; set; } = TimeSpan.FromMinutes(3);

    public ThermalSnapshot? LatestSnapshot { get; private set; }

    public void Start()
    {
        lock (_gate)
        {
            if (IsRunning)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            IsRunning = true;
            _ = Task.Run(() => LoopAsync(token), token);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!IsRunning)
            {
                return;
            }

            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            IsRunning = false;
        }
    }

    public void ResetPeaks()
    {
        ThermalSnapshot? updated = null;
        lock (_gate)
        {
            _peakCpuTempC = LatestSnapshot?.CpuTempC;
            _peakGpuTempC = LatestSnapshot?.GpuTempC;
            _throttleEventCount = 0;
            _lastThrottleAt = null;
            _consecutiveThrottleSamples = 0;
            _wasAlerted = false;
            if (LatestSnapshot is not null)
            {
                updated = LatestSnapshot with
                {
                    PeakCpuTempC = _peakCpuTempC,
                    PeakGpuTempC = _peakGpuTempC,
                    ThrottleEventCount = 0,
                    LastThrottleAt = null,
                };
                LatestSnapshot = updated;
            }
        }

        if (updated is not null)
        {
            SnapshotUpdated?.Invoke(this, updated);
        }
    }

    /// <summary>Samples CPU &amp; GPU telemetry once and updates thermal state (exposed for deterministic tests).</summary>
    public ThermalSnapshot SampleOnce(DateTime now)
    {
        CpuThermalSample? cpu = null;
        try
        {
            cpu = _native.SampleCpuThermal();
        }
        catch
        {
            // Ignore transient sensor failure.
        }

        GpuTelemetry? gpu = null;
        var canQueryGpu = HasNvidiaGpu && (!IsLaptop || _native.GetCurrentPowerSource() != PowerSource.Battery);
        if (canQueryGpu)
        {
            try
            {
                gpu = _native.QueryNvidiaGpu();
            }
            catch
            {
                // Ignore transient nvidia-smi failure.
            }
        }

        ThermalSnapshot snapshot;
        var raiseAlert = false;
        var logRecovery = false;

        lock (_gate)
        {
            snapshot = ThermalRules.Evaluate(
                cpu,
                gpu,
                TurboDisabledByCoolPreset,
                _peakCpuTempC,
                _peakGpuTempC,
                _throttleEventCount,
                _lastThrottleAt,
                now);

            _peakCpuTempC = snapshot.PeakCpuTempC;
            _peakGpuTempC = snapshot.PeakGpuTempC;

            if (snapshot.OverallStatus == ThermalSeverity.Throttling)
            {
                _consecutiveThrottleSamples++;
                if (_consecutiveThrottleSamples >= Math.Max(1, ConsecutiveSamplesForAlert))
                {
                    if (!_wasAlerted)
                    {
                        _throttleEventCount++;
                        _lastThrottleAt = now;
                        _wasAlerted = true;
                        snapshot = snapshot with
                        {
                            ThrottleEventCount = _throttleEventCount,
                            LastThrottleAt = _lastThrottleAt,
                        };
                    }

                    if (Enabled && (_lastAlertRaisedAt is null || now - _lastAlertRaisedAt.Value >= AlertCooldown))
                    {
                        _lastAlertRaisedAt = now;
                        raiseAlert = true;
                    }
                }
            }
            else
            {
                if (Enabled && _wasAlerted && snapshot.OverallStatus == ThermalSeverity.Normal)
                {
                    logRecovery = true;
                }

                _consecutiveThrottleSamples = 0;
                _wasAlerted = false;
            }

            LatestSnapshot = snapshot;
        }

        if (raiseAlert)
        {
            _log.Warn($"{snapshot.Headline} — {snapshot.Advisory}");
            ThrottleAlertRaised?.Invoke(this, snapshot);
        }
        else if (logRecovery)
        {
            _log.Info($"Nhiệt độ CPU/GPU đã hạ xuống mức ổn định ({snapshot.Headline}).");
        }

        SnapshotUpdated?.Invoke(this, snapshot);
        return snapshot;
    }

    private async Task LoopAsync(CancellationToken token)
    {
        try
        {
            SampleOnce(DateTime.UtcNow);
        }
        catch
        {
            // Continue periodic monitoring.
        }

        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(PollInterval, token).ConfigureAwait(false);
                SampleOnce(DateTime.UtcNow);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.Warn($"Thermal monitor: {ex.Message}");
            }
        }
    }

    public void Dispose() => Stop();
}
