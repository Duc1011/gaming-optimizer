namespace GameOptimizer.Core.Models;

/// <param name="TotalMb">Installed physical memory visible to Windows.</param>
/// <param name="AvailableMb">Task Manager "Available" (free + zeroed + standby).</param>
/// <param name="StandbyMb">Standby (cached) list size, when it could be read.</param>
/// <param name="FreeMb">Truly free memory (free + zeroed pages) — what a standby purge increases.</param>
public sealed record MemoryStatus(long TotalMb, long AvailableMb, long? StandbyMb, long? FreeMb);

/// <summary>System timer resolution in milliseconds (coarsest, finest, current).</summary>
public sealed record TimerResolutionInfo(double CoarsestMs, double FinestMs, double CurrentMs);

public sealed record PowerSchemeInfo(Guid Id, string Name);

public sealed record ForegroundProcessInfo(
    int ProcessId,
    string ProcessName,
    string? ExecutablePath,
    bool IsFullscreen,
    long WorkingSetMb);

public sealed record BackgroundCpuSample(int ProcessId, string ProcessName, long? Identity = null, long? CpuTicks = null);

/// <summary>Asymmetric CPU Set topology (Intel Hybrid P/E cores or AMD Dual-CCD 3D V-Cache).</summary>
public sealed record CpuSetTopology(
    uint[] PrimaryGameCpuSetIds,
    uint[] SecondaryBackgroundCpuSetIds,
    string Description)
{
    public bool HasAsymmetry => PrimaryGameCpuSetIds.Length > 0 && SecondaryBackgroundCpuSetIds.Length > 0;
}

public sealed record SystemLoadInfo(
    int BackgroundProcessCount,
    int BackgroundHogCount,
    long BackgroundHogRamMb,
    IReadOnlyList<string> ActiveHogNames,
    long BackgroundHogVramMb = 0,
    IReadOnlyList<string>? ActiveVramHogNames = null);

public enum MetricDirection
{
    Neutral,
    HigherIsBetter,
    LowerIsBetter,
}

public enum MetricVerdict
{
    Unchanged,
    Improved,
    Degraded,
    InfoChanged,
}

/// <summary>Directional before/after evaluation for one diagnostic metric so UI never marks regressions green.</summary>
public sealed record DiagnosticComparisonRow(
    string Key,
    string Label,
    string BeforeText,
    string AfterText,
    MetricDirection Direction,
    MetricVerdict Verdict,
    string? Detail = null)
{
    public bool Improved => Verdict == MetricVerdict.Improved;

    public bool Degraded => Verdict == MetricVerdict.Degraded;
}

public sealed record LogEntry(
    DateTime Time,
    LogLevel Level,
    string Message,
    string? TweakId = null,
    string? OldValue = null,
    string? NewValue = null);

/// <summary>
/// One reading of the real CPU clock: Windows' "% Processor Performance" counter (the source Task Manager uses) times
/// the base clock. Above 100 % = Turbo/Boost; ≈100 % under load = Boost disabled.
/// </summary>
public sealed record CpuClockReading(double EffectiveMhz, double BaseMhz, double PerformancePercent);

/// <summary>NVIDIA GPU telemetry from nvidia-smi (fields null when not reported).</summary>
public sealed record GpuTelemetry(
    double? TemperatureC,
    double? GraphicsClockMhz,
    double? PowerWatts,
    string? ThrottleReason = null,
    string? PcieLinkSummary = null,
    bool PcieLinkMismatch = false,
    double? UtilizationPct = null,
    double? VramUsedMb = null,
    double? VramTotalMb = null);

/// <summary>Result of the short all-core CPU load test.</summary>
public sealed record CpuLoadTestResult(double PeakMhz, double AverageMhz, double BaseMhz, int Samples)
{
    /// <summary>True when the peak stays within 5 % of the base clock — Turbo Boost is effectively off.</summary>
    public bool BoostLooksDisabled => BaseMhz > 0 && PeakMhz <= BaseMhz * 1.05;
}

public sealed record DiagnosticSnapshot
{
    public DateTime TakenAt { get; init; } = DateTime.Now;

    public long TotalRamMb { get; init; }

    public long AvailableRamMb { get; init; }

    public long? FreeRamMb { get; init; }

    public long? StandbyRamMb { get; init; }

    public string PowerPlan { get; init; } = "?";

    public string PowerOverlay { get; init; } = "—";

    public bool VbsRunning { get; init; }

    public bool HvciRunning { get; init; }

    public string VbsStatusText { get; init; } = "—";

    public string VbsAdvisoryText { get; init; } = string.Empty;

    public bool? HagsEnabled { get; init; }

    public long PrimaryGpuVramMb { get; init; }

    public string HagsVerdictText { get; init; } = "—";

    public bool BoostActive { get; init; }

    public bool GlobalTimerResolutionEnabled { get; init; }

    public string? BoostedGameName { get; init; }

    public int ThrottledHogCount { get; init; }

    public int BackgroundHogCount { get; init; }

    public long BackgroundHogRamMb { get; init; }

    public IReadOnlyList<string> ActiveHogNames { get; init; } = Array.Empty<string>();

    public long BackgroundHogVramMb { get; init; }

    public IReadOnlyList<string> ActiveVramHogNames { get; init; } = Array.Empty<string>();

    public bool PingMeasured { get; init; }

    public string PingTarget { get; init; } = string.Empty;

    public double? PingAvgMs { get; init; }

    public double? PingJitterMs { get; init; }

    public double PingLossPercent { get; init; }

    public double? TimerResolutionMs { get; init; }

    public int OptimizedCount { get; init; }

    public int ApplicableCount { get; init; }

    /// <summary>Real CPU clock at capture time (idle-ish: use the load test to see the boost ceiling).</summary>
    public double? CpuEffectiveMhz { get; init; }

    public double? CpuBaseMhz { get; init; }

    public GpuTelemetry? Gpu { get; init; }

    /// <summary>Why GPU telemetry is missing (no NVIDIA GPU, on battery so the dGPU is not woken, nvidia-smi absent).</summary>
    public string GpuNote { get; init; } = string.Empty;

    public int RamDimmCount { get; init; }

    public int RamConfiguredMhz { get; init; }

    public int RamMaxSpeedMhz { get; init; }

    public bool IsLikelySingleChannel { get; init; }

    public bool IsRamBelowRatedSpeed { get; init; }

    public int CurrentRefreshHz { get; init; }

    public int MaxSupportedRefreshHz { get; init; }

    public bool IsRefreshRateSuboptimal { get; init; }

    public string? GpuThrottleReason { get; init; }

    public string? PcieLinkSummary { get; init; }

    public bool PcieLinkMismatch { get; init; }

    public double? GpuUtilizationPct { get; init; }

    public double? GpuVramUsedMb { get; init; }

    /// <summary>Actionable Vietnamese hardware/BIOS bottleneck advisories (XMP, Dual-Channel, Hz, PCIe, Thermal/Power throttle).</summary>
    public IReadOnlyList<string> HardwareAdvisories { get; init; } = Array.Empty<string>();

    /// <summary>
    /// IsOptimal of every supported, non-stateless tweak at capture time (keyed by tweak id). Lets the UI recount
    /// "X/Y optimized" for whichever preset is selected without re-measuring.
    /// </summary>
    public IReadOnlyDictionary<string, bool> TweakOptimal { get; init; } = new Dictionary<string, bool>(StringComparer.Ordinal);
}

public enum ThermalSeverity
{
    Normal,
    Warm,
    Throttling,
}

public sealed record CpuThermalSample(
    double? TemperatureC,
    double? EffectiveMhz,
    double? BaseMhz,
    double? PerformancePercent,
    double? LoadPercent,
    double? PerformanceLimitPercent);

public sealed record ThermalSnapshot(
    DateTime SampledAt,
    ThermalSeverity OverallStatus,
    ThermalSeverity CpuStatus,
    ThermalSeverity GpuStatus,
    double? CpuTempC,
    double? CpuClockMhz,
    double? CpuBaseMhz,
    double? CpuLoadPct,
    double? CpuPerfLimitPct,
    string CpuReason,
    double? GpuTempC,
    double? GpuClockMhz,
    double? GpuPowerWatts,
    string? GpuThrottleReason,
    string GpuReason,
    double? PeakCpuTempC,
    double? PeakGpuTempC,
    int ThrottleEventCount,
    DateTime? LastThrottleAt,
    string Headline,
    string Detail,
    string Advisory);
