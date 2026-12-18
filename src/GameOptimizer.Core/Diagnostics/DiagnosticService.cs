using System.Globalization;
using System.Net.NetworkInformation;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;
using GameOptimizer.Hardware;

namespace GameOptimizer.Diagnostics;

/// <summary>
/// FPS-first Before/After diagnostics: VBS/HVCI health, HAGS + VRAM verdict, Power Plan &amp; Overlay,
/// Free/Standby RAM, background resource-hog load, Timer Resolution &amp; Gaming Boost status,
/// and optional lightweight network ping (skipped by default so RAM/FPS refreshes stay instant).
/// </summary>
public sealed class DiagnosticService : IDiagnosticService
{
    public const string DefaultPingTarget = "1.1.1.1";
    public const int QuickPingCount = 4;

    private readonly SystemServices _services;
    private readonly ILogSink _log;
    private readonly GamingBoostService? _boost;

    public DiagnosticService(SystemServices services, ILogSink log, GamingBoostService? boost = null)
    {
        // Diagnostics never write: always the read-only view.
        _services = services.AsReadOnly();
        _log = log;
        _boost = boost;
    }

    public Task<DiagnosticSnapshot> CaptureAsync(
        HardwareProfile profile,
        IReadOnlyList<TweakPlanItem> plan,
        UserPreset preset,
        TweakOptions options,
        CancellationToken cancellationToken = default) =>
        CaptureAsync(profile, plan, preset, options, includeNetworkPing: false, cancellationToken);

    public async Task<DiagnosticSnapshot> CaptureAsync(
        HardwareProfile profile,
        IReadOnlyList<TweakPlanItem> plan,
        UserPreset preset,
        TweakOptions options,
        bool includeNetworkPing,
        CancellationToken cancellationToken = default)
    {
        Task<PingResult?> pingTask = includeNetworkPing
            ? MeasureOptionalPingAsync(cancellationToken)
            : Task.FromResult<PingResult?>(null);

        var local = await Task.Run(
            () =>
            {
                var mem = Safe(() => _services.Native.GetMemoryStatus(), new MemoryStatus(profile.RamTotalMb, 0, null, null));
                var timer = Safe(() => _services.Native.QueryTimerResolution(), null);
                var load = Safe(() => _services.Native.GetSystemLoad(), null);
                var planName = Safe(
                    () =>
                    {
                        var active = _services.Power.GetActiveScheme();
                        return _services.Power.ListSchemes().FirstOrDefault(s => s.Id == active)?.Name ?? "?";
                    },
                    "?");
                var overlayName = Safe(() => FormatOverlay(_services.Power.GetActiveOverlayScheme()), "—");

                var hagsEnabled = Safe(ReadHagsState, profile.CurrentHagsEnabled);
                var globalTimer = Safe(ReadGlobalTimerFlag, profile.GlobalTimerResolutionEnabled);

                // States of every supported configuration tweak (not only the selected ones), so the UI can
                // recount X/Y for any preset; the counts themselves come from the shared PresetProgress.
                var context = new TweakContext(profile, _services, preset, options, NullLogSink.Instance);
                var states = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var item in plan.Where(p => p.Supported && !p.Tweak.IsStateless))
                {
                    states[item.Tweak.Id] = Safe(() => item.Tweak.GetCurrentState(context).IsOptimal, false);
                }

                var progress = PresetProgress.Compute(plan, id => states.TryGetValue(id, out var ok) && ok);
                var cpu = Safe(() => _services.Native.SampleCpuClock(), null);
                var (gpu, gpuNote) = ReadGpuTelemetry(profile);
                return (mem, timer, load, planName, overlayName, hagsEnabled, globalTimer, progress, states, cpu, gpu, gpuNote);
            },
            cancellationToken).ConfigureAwait(false);

        var ping = await pingTask.ConfigureAwait(false);
        var (vbsText, vbsAdvisory) = BuildVbsSummary(profile.VbsRunning, profile.HvciRunning);
        var hagsVerdict = BuildHagsVerdict(profile, local.hagsEnabled);
        var advisories = BuildHardwareAdvisories(profile, local.gpu);

        return new DiagnosticSnapshot
        {
            TakenAt = DateTime.Now,
            TotalRamMb = local.mem.TotalMb,
            AvailableRamMb = local.mem.AvailableMb,
            FreeRamMb = local.mem.FreeMb,
            StandbyRamMb = local.mem.StandbyMb,
            PowerPlan = local.planName,
            PowerOverlay = local.overlayName,
            VbsRunning = profile.VbsRunning,
            HvciRunning = profile.HvciRunning,
            VbsStatusText = vbsText,
            VbsAdvisoryText = vbsAdvisory,
            HagsEnabled = local.hagsEnabled,
            PrimaryGpuVramMb = profile.PrimaryGpuVramMb,
            HagsVerdictText = hagsVerdict,
            BoostActive = _boost?.IsActive ?? false,
            GlobalTimerResolutionEnabled = local.globalTimer,
            BoostedGameName = _boost?.BoostedGameName,
            ThrottledHogCount = _boost?.ThrottledHogCount ?? 0,
            BackgroundHogCount = local.load?.BackgroundHogCount ?? 0,
            BackgroundHogRamMb = local.load?.BackgroundHogRamMb ?? 0,
            ActiveHogNames = local.load?.ActiveHogNames ?? Array.Empty<string>(),
            BackgroundHogVramMb = local.load?.BackgroundHogVramMb ?? 0,
            ActiveVramHogNames = local.load?.ActiveVramHogNames ?? Array.Empty<string>(),
            TimerResolutionMs = local.timer?.CurrentMs,
            PingMeasured = ping is not null,
            PingTarget = ping is not null ? DefaultPingTarget : string.Empty,
            PingAvgMs = ping?.AverageMs,
            PingJitterMs = ping?.JitterMs,
            PingLossPercent = ping?.LossPercent ?? 0,
            OptimizedCount = local.progress.Optimized,
            ApplicableCount = local.progress.Total,
            TweakOptimal = local.states,
            CpuEffectiveMhz = local.cpu?.EffectiveMhz,
            CpuBaseMhz = local.cpu?.BaseMhz,
            Gpu = local.gpu,
            GpuNote = local.gpuNote,
            RamDimmCount = profile.RamDimmCount,
            RamConfiguredMhz = profile.RamConfiguredMhz,
            RamMaxSpeedMhz = profile.RamMaxSpeedMhz,
            IsLikelySingleChannel = profile.IsLikelySingleChannel,
            IsRamBelowRatedSpeed = profile.IsRamBelowRatedSpeed,
            CurrentRefreshHz = profile.CurrentRefreshHz,
            MaxSupportedRefreshHz = profile.MaxSupportedRefreshHz,
            IsRefreshRateSuboptimal = profile.IsRefreshRateSuboptimal,
            GpuThrottleReason = local.gpu?.ThrottleReason,
            PcieLinkSummary = local.gpu?.PcieLinkSummary,
            PcieLinkMismatch = local.gpu?.PcieLinkMismatch ?? false,
            GpuUtilizationPct = local.gpu?.UtilizationPct,
            GpuVramUsedMb = local.gpu?.VramUsedMb,
            HardwareAdvisories = advisories,
        };
    }

    /// <summary>
    /// nvidia-smi wakes a sleeping laptop dGPU, so on battery it is not called (it would cost battery and is not
    /// what you want to measure anyway). Desktops and laptops on AC are measured.
    /// </summary>
    private (GpuTelemetry? Gpu, string Note) ReadGpuTelemetry(HardwareProfile profile)
    {
        if (!profile.Gpus.Any(g => g.Vendor == GpuVendor.Nvidia))
        {
            return (null, "Không có GPU NVIDIA");
        }

        if (profile.IsLaptop && Safe(() => _services.Native.GetCurrentPowerSource(), PowerSource.Ac) != PowerSource.Ac)
        {
            return (null, "Đang dùng pin — không đánh thức GPU rời để đo");
        }

        var gpu = Safe(() => _services.Native.QueryNvidiaGpu(), null);
        return gpu is null ? (null, "Không đọc được (cần driver NVIDIA / nvidia-smi)") : (gpu, string.Empty);
    }

    private static async Task<PingResult?> MeasureOptionalPingAsync(CancellationToken cancellationToken) =>
        await PingProbe.MeasureAsync(DefaultPingTarget, QuickPingCount, cancellationToken).ConfigureAwait(false);

    private bool? ReadHagsState()
    {
        var raw = _services.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode)?.AsNumber;
        return raw switch
        {
            2 => true,
            1 => false,
            _ => null,
        };
    }

    private bool ReadGlobalTimerFlag() =>
        _services.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.SessionManagerKernel, RegistryPaths.GlobalTimerResolutionRequests)?.AsNumber == 1;

    public static string FormatOverlay(Guid? overlay)
    {
        if (overlay is null)
        {
            return "—";
        }

        if (overlay == PowerGuids.OverlayBestPerformance)
        {
            return "Best Performance";
        }

        if (overlay == PowerGuids.OverlayBetterBattery)
        {
            return "Better Battery";
        }

        if (overlay == PowerGuids.OverlayBalanced)
        {
            return "Balanced";
        }

        return overlay.Value.ToString("D");
    }

    public static (string StatusText, string AdvisoryText) BuildVbsSummary(bool vbsRunning, bool hvciRunning)
    {
        var status = (vbsRunning, hvciRunning) switch
        {
            (true, true) => "VBS và Memory Integrity đang chạy",
            (true, false) => "Chỉ phát hiện VBS đang chạy",
            (false, true) => "Phát hiện Memory Integrity đang chạy",
            _ => "Chưa phát hiện VBS hoặc Memory Integrity đang chạy",
        };

        return (status, "Xem Chi tiết cách ly lõi trong Windows Security để kiểm tra cấu hình. Giữ cùng cấu hình bảo mật khi so sánh FPS trước và sau.");
    }

    public static string BuildHagsVerdict(HardwareProfile profile, bool? hagsEnabled)
    {
        var gpu = profile.PrimaryGpu;
        var vramLabel = gpu is not null && gpu.VramMb > 0
            ? $"{Math.Round(gpu.VramMb / 1024.0, MidpointRounding.AwayFromZero):0} GB VRAM"
            : "VRAM ?";

        var configuration = hagsEnabled switch
        {
            true => "Cấu hình BẬT",
            false => "Cấu hình TẮT",
            null => "Mặc định Windows hoặc chưa đọc được",
        };

        return $"{configuration} · {vramLabel}";
    }

    /// <summary>Builds actionable Vietnamese hardware/BIOS bottleneck advisories from profile + GPU telemetry.</summary>
    public static IReadOnlyList<string> BuildHardwareAdvisories(HardwareProfile profile, GpuTelemetry? gpu)
    {
        var list = new List<string>();

        if (profile.IsLikelySingleChannel)
        {
            list.Add("RAM 1 thanh (Single-Channel): băng thông bộ nhớ bị giảm một nửa — lắp thêm 1 thanh cùng dung lượng/bus để chạy Dual-Channel giúp cải thiện đáng kể FPS và 1% Low.");
        }

        if (profile.IsRamBelowRatedSpeed)
        {
            list.Add($"RAM đang chạy {profile.RamConfiguredMhz} MHz (thấp hơn mức {profile.RamMaxSpeedMhz} MHz): vào BIOS bật XMP / EXPO / DOCP để đạt đúng băng thông thiết kế.");
        }

        if (profile.IsRefreshRateSuboptimal)
        {
            list.Add($"Màn hình đang chạy {profile.CurrentRefreshHz} Hz (hỗ trợ tối đa {profile.MaxSupportedRefreshHz} Hz): vào Settings → System → Display → Advanced display để chuyển lên {profile.MaxSupportedRefreshHz} Hz.");
        }

        if (gpu?.PcieLinkMismatch == true && !profile.IsLaptop)
        {
            list.Add($"Khe PCIe GPU đang chạy dưới chuẩn ({gpu.PcieLinkSummary}): kiểm tra lại khe PCIe x16 gần CPU hoặc dây riser.");
        }

        if (!string.IsNullOrEmpty(gpu?.ThrottleReason))
        {
            list.Add($"GPU đang bị bóp xung ({gpu.ThrottleReason}): kiểm tra nhiệt độ/quạt tản nhiệt hoặc cấu hình Power Limit / Undervolt.");
        }

        return list;
    }

    private T Safe<T>(Func<T> func, T fallback)
    {
        try
        {
            return func();
        }
        catch (Exception ex)
        {
            _log.Debug($"Chẩn đoán: {ex.Message}");
            return fallback;
        }
    }
}

/// <summary>
/// Directional before/after comparison so the UI never marks degraded metrics (higher ping, lower free RAM,
/// higher timer resolution, more background RAM load) as green "Improved".
/// </summary>
public static class DiagnosticComparer
{
    public static MetricVerdict EvaluateNumeric(
        double? before,
        double? after,
        MetricDirection direction,
        double tolerance = 0.01)
    {
        if (before is null || after is null)
        {
            return MetricVerdict.Unchanged;
        }

        var delta = after.Value - before.Value;
        if (Math.Abs(delta) < tolerance)
        {
            return MetricVerdict.Unchanged;
        }

        return direction switch
        {
            MetricDirection.HigherIsBetter => delta > 0 ? MetricVerdict.Improved : MetricVerdict.Degraded,
            MetricDirection.LowerIsBetter => delta < 0 ? MetricVerdict.Improved : MetricVerdict.Degraded,
            _ => MetricVerdict.InfoChanged,
        };
    }

    public static MetricVerdict EvaluateText(string before, string after) =>
        string.Equals(before, after, StringComparison.Ordinal) || after == "—"
            ? MetricVerdict.Unchanged
            : MetricVerdict.InfoChanged;

    /// <summary>
    /// "1 ms (chưa bật Gaming Boost)" / "0.5 ms (Gaming Boost ĐANG BẬT)" so a 1 ms value after a reboot is not
    /// mistaken for a lost optimization (the 0.5 ms timer is a runtime request, it never survives a reboot).
    /// </summary>
    public static string FormatTimer(DiagnosticSnapshot s)
    {
        if (s.TimerResolutionMs is null)
        {
            return "—";
        }

        return $"{s.TimerResolutionMs.Value.ToString("0.###", CultureInfo.InvariantCulture)} ms";
    }

    /// <summary>Recounts a snapshot's X/Y for another preset's plan (preset switch without re-measuring).</summary>
    public static DiagnosticSnapshot Recount(DiagnosticSnapshot snapshot, IReadOnlyList<TweakPlanItem> plan)
    {
        var progress = PresetProgress.FromSnapshot(snapshot, plan);
        return snapshot with { OptimizedCount = progress.Optimized, ApplicableCount = progress.Total };
    }

    public static IReadOnlyList<DiagnosticComparisonRow> Compare(DiagnosticSnapshot before, DiagnosticSnapshot? after)
    {
        var rows = new List<DiagnosticComparisonRow>();

        string FmtRam(DiagnosticSnapshot s) => $"{s.AvailableRamMb / 1024.0:0.0} / {s.TotalRamMb / 1024.0:0.0} GB";
        string FmtFree(DiagnosticSnapshot s) => s.FreeRamMb is null ? "—" : $"{s.FreeRamMb / 1024.0:0.00} GB";
        string FmtStandby(DiagnosticSnapshot s) => s.StandbyRamMb is null ? "—" : $"{s.StandbyRamMb / 1024.0:0.00} GB";
        string FmtPlan(DiagnosticSnapshot s) => s.PowerOverlay != "—" ? $"{s.PowerPlan} · {s.PowerOverlay}" : s.PowerPlan;
        string FmtTimer(DiagnosticSnapshot s) => FormatTimer(s);
        string FmtHogs(DiagnosticSnapshot s) => s.BackgroundHogCount == 0
            ? "0 tiến trình nền nặng"
            : $"{s.BackgroundHogCount} tiến trình ({s.BackgroundHogRamMb / 1024.0:0.00} GB)";
        string FmtBoost(DiagnosticSnapshot s) => !s.BoostActive
            ? "TẮT"
            : s.BoostedGameName is not null
                ? $"BẬT · Game: {s.BoostedGameName} · Hạ {s.ThrottledHogCount} nền"
                : "BẬT · Đang chờ game";
        string FmtCount(DiagnosticSnapshot s) => $"{s.OptimizedCount}/{s.ApplicableCount}";

        rows.Add(new DiagnosticComparisonRow(
            "vbs",
            "VBS / HVCI (Core Isolation)",
            before.VbsStatusText,
            after is null ? "—" : after.VbsStatusText,
            MetricDirection.Neutral,
            after is null ? MetricVerdict.Unchanged : EvaluateText(before.VbsStatusText, after.VbsStatusText),
            (after ?? before).VbsAdvisoryText));

        rows.Add(new DiagnosticComparisonRow(
            "hags",
            "HAGS & VRAM GPU",
            before.HagsVerdictText,
            after is null ? "—" : after.HagsVerdictText,
            MetricDirection.Neutral,
            after is null ? MetricVerdict.Unchanged : EvaluateText(before.HagsVerdictText, after.HagsVerdictText)));

        rows.Add(new DiagnosticComparisonRow(
            "plan",
            "Power Plan / Overlay",
            FmtPlan(before),
            after is null ? "—" : FmtPlan(after),
            MetricDirection.Neutral,
            after is null ? MetricVerdict.Unchanged : EvaluateText(FmtPlan(before), FmtPlan(after))));

        rows.Add(new DiagnosticComparisonRow(
            "cpuclk",
            "Xung CPU thực tế",
            TelemetryFormat.FormatCpu(before.CpuEffectiveMhz, before.CpuBaseMhz),
            after is null ? "—" : TelemetryFormat.FormatCpu(after.CpuEffectiveMhz, after.CpuBaseMhz),
            MetricDirection.Neutral,
            after is null ? MetricVerdict.Unchanged : EvaluateNumeric(before.CpuEffectiveMhz, after.CpuEffectiveMhz, MetricDirection.Neutral, tolerance: 150),
            "Đo lúc máy gần như rảnh nên thấp hơn xung tối đa là bình thường. Bấm \"Đo xung CPU khi tải\" để xem xung cao nhất (Turbo Boost bật/tắt)."));

        rows.Add(new DiagnosticComparisonRow(
            "gpu",
            "GPU NVIDIA (°C · MHz · W)",
            TelemetryFormat.FormatGpu(before.Gpu, before.GpuNote),
            after is null ? "—" : TelemetryFormat.FormatGpu(after.Gpu, after.GpuNote),
            MetricDirection.Neutral,
            after is null ? MetricVerdict.Unchanged : EvaluateText(TelemetryFormat.FormatGpu(before.Gpu, before.GpuNote), TelemetryFormat.FormatGpu(after.Gpu, after.GpuNote)),
            BuildGpuTelemetryDetail(after ?? before)));

        if (before.RamDimmCount > 0 || before.RamConfiguredMhz > 0)
        {
            string FmtRamHw(DiagnosticSnapshot s)
            {
                var ch = s.RamDimmCount == 1 ? "1 thanh (Single-Channel ⚠)" : s.RamDimmCount > 1 ? $"{s.RamDimmCount} thanh" : string.Empty;
                var mhz = s.RamConfiguredMhz > 0
                    ? (s.IsRamBelowRatedSpeed ? $"{s.RamConfiguredMhz}/{s.RamMaxSpeedMhz} MHz (XMP tắt ⚠)" : $"{s.RamConfiguredMhz} MHz")
                    : string.Empty;
                return string.Join(" · ", new[] { ch, mhz }.Where(x => !string.IsNullOrEmpty(x)));
            }

            rows.Add(new DiagnosticComparisonRow(
                "ramhw",
                "RAM Bus & Kênh (BIOS)",
                FmtRamHw(before),
                after is null ? "—" : FmtRamHw(after),
                MetricDirection.Neutral,
                MetricVerdict.Unchanged,
                (after ?? before).IsLikelySingleChannel || (after ?? before).IsRamBelowRatedSpeed
                    ? "Vào BIOS bật XMP/EXPO hoặc dùng 2 thanh RAM cùng bus để mở khóa băng thông."
                    : null));
        }

        if (before.CurrentRefreshHz > 0)
        {
            string FmtHz(DiagnosticSnapshot s) => s.IsRefreshRateSuboptimal
                ? $"{s.CurrentRefreshHz} Hz (hỗ trợ {s.MaxSupportedRefreshHz} Hz ⚠)"
                : $"{s.CurrentRefreshHz} Hz";

            rows.Add(new DiagnosticComparisonRow(
                "display",
                "Tần số quét màn hình",
                FmtHz(before),
                after is null ? "—" : FmtHz(after),
                MetricDirection.HigherIsBetter,
                after is null ? MetricVerdict.Unchanged : EvaluateNumeric(before.CurrentRefreshHz, after.CurrentRefreshHz, MetricDirection.HigherIsBetter, tolerance: 1),
                (after ?? before).IsRefreshRateSuboptimal
                    ? $"Đổi lên {(after ?? before).MaxSupportedRefreshHz} Hz trong Windows Settings → Display → Advanced display."
                    : null));
        }

        rows.Add(new DiagnosticComparisonRow(
            "free",
            "RAM trống thực (Free)",
            FmtFree(before),
            after is null ? "—" : FmtFree(after),
            MetricDirection.HigherIsBetter,
            after is null ? MetricVerdict.Unchanged : EvaluateNumeric(before.FreeRamMb, after.FreeRamMb, MetricDirection.HigherIsBetter, tolerance: 64)));

        rows.Add(new DiagnosticComparisonRow(
            "standby",
            "Standby RAM (cache)",
            FmtStandby(before),
            after is null ? "—" : FmtStandby(after),
            MetricDirection.LowerIsBetter,
            after is null ? MetricVerdict.Unchanged : EvaluateNumeric(before.StandbyRamMb, after.StandbyRamMb, MetricDirection.LowerIsBetter, tolerance: 64)));

        rows.Add(new DiagnosticComparisonRow(
            "ram",
            "RAM khả dụng",
            FmtRam(before),
            after is null ? "—" : FmtRam(after),
            MetricDirection.HigherIsBetter,
            after is null ? MetricVerdict.Unchanged : EvaluateNumeric(before.AvailableRamMb, after.AvailableRamMb, MetricDirection.HigherIsBetter, tolerance: 64)));

        rows.Add(new DiagnosticComparisonRow(
            "bghogs",
            "Tải tiến trình nền nặng",
            FmtHogs(before),
            after is null ? "—" : FmtHogs(after),
            MetricDirection.LowerIsBetter,
            after is null ? MetricVerdict.Unchanged : EvaluateNumeric(before.BackgroundHogRamMb, after.BackgroundHogRamMb, MetricDirection.LowerIsBetter, tolerance: 64),
            (after ?? before).ActiveHogNames.Count > 0 ? string.Join(", ", (after ?? before).ActiveHogNames) : null));

        rows.Add(new DiagnosticComparisonRow(
            "timer",
            "Timer Resolution",
            FmtTimer(before),
            after is null ? "—" : FmtTimer(after),
            MetricDirection.LowerIsBetter,
            after is null ? MetricVerdict.Unchanged : EvaluateNumeric(before.TimerResolutionMs, after.TimerResolutionMs, MetricDirection.LowerIsBetter, tolerance: 0.1)));

        rows.Add(new DiagnosticComparisonRow(
            "boost",
            "Gaming Boost (Runtime)",
            FmtBoost(before),
            after is null ? "—" : FmtBoost(after),
            MetricDirection.HigherIsBetter,
            after is null
                ? MetricVerdict.Unchanged
                : EvaluateNumeric(before.BoostActive ? 1 : 0, after.BoostActive ? 1 : 0, MetricDirection.HigherIsBetter, tolerance: 0.5)));

        rows.Add(new DiagnosticComparisonRow(
            "count",
            "Hạng mục đã tối ưu",
            FmtCount(before),
            after is null ? "—" : FmtCount(after),
            MetricDirection.HigherIsBetter,
            after is null ? MetricVerdict.Unchanged : EvaluateNumeric(before.OptimizedCount, after.OptimizedCount, MetricDirection.HigherIsBetter, tolerance: 0.5)));

        if (before.PingMeasured || after?.PingMeasured == true)
        {
            string FmtPing(DiagnosticSnapshot s) => !s.PingMeasured ? "—" : s.PingAvgMs is null ? "không phản hồi" : $"{s.PingAvgMs:0.0} ms";
            string FmtJitter(DiagnosticSnapshot s) => !s.PingMeasured ? "—" : s.PingJitterMs is null ? $"— / {s.PingLossPercent:0}%" : $"{s.PingJitterMs:0.0} ms / {s.PingLossPercent:0}%";

            rows.Add(new DiagnosticComparisonRow(
                "ping",
                "Ping 1.1.1.1 (Mạng)",
                FmtPing(before),
                after is null ? "—" : FmtPing(after),
                MetricDirection.LowerIsBetter,
                after is null ? MetricVerdict.Unchanged : EvaluateNumeric(before.PingAvgMs, after.PingAvgMs, MetricDirection.LowerIsBetter, tolerance: 1.0)));

            rows.Add(new DiagnosticComparisonRow(
                "jitter",
                "Jitter / mất gói (Mạng)",
                FmtJitter(before),
                after is null ? "—" : FmtJitter(after),
                MetricDirection.LowerIsBetter,
                after is null ? MetricVerdict.Unchanged : EvaluateNumeric(before.PingJitterMs, after.PingJitterMs, MetricDirection.LowerIsBetter, tolerance: 0.5)));
        }

        return rows;
    }

    private static string BuildGpuTelemetryDetail(DiagnosticSnapshot s)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(s.PcieLinkSummary))
        {
            parts.Add(s.PcieLinkMismatch ? $"⚠ {s.PcieLinkSummary}" : s.PcieLinkSummary);
        }

        if (s.GpuUtilizationPct is not null)
        {
            parts.Add($"Tải GPU: {s.GpuUtilizationPct:0}%");
        }

        if (s.GpuVramUsedMb is not null)
        {
            parts.Add($"VRAM dùng: {s.GpuVramUsedMb / 1024.0:0.00} GB");
        }

        if (!string.IsNullOrEmpty(s.GpuThrottleReason))
        {
            parts.Add($"⚠ Bóp xung: {s.GpuThrottleReason}");
        }

        return parts.Count > 0
            ? string.Join(" · ", parts)
            : "Đo bằng nvidia-smi của driver NVIDIA. Ngoài game GPU rảnh nên nhiệt độ/xung thấp — muốn xem trong game hãy bật MSI Afterburner.";
    }
}

public sealed record PingResult(double? AverageMs, double? JitterMs, double LossPercent);

public static class PingProbe
{
    public static async Task<PingResult> MeasureAsync(string host, int count, CancellationToken cancellationToken)
    {
        var samples = new List<double>();
        try
        {
            using var ping = new Ping();
            for (var i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var reply = await ping.SendPingAsync(host, 1000).ConfigureAwait(false);
                    if (reply.Status == IPStatus.Success)
                    {
                        samples.Add(reply.RoundtripTime);
                    }
                }
                catch (PingException)
                {
                    // Counted as loss.
                }

                await Task.Delay(150, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new PingResult(null, null, 100);
        }

        return Summarize(samples, count);
    }

    /// <summary>Average, jitter (mean absolute difference between consecutive samples) and loss.</summary>
    public static PingResult Summarize(IReadOnlyList<double> samples, int sent)
    {
        var loss = sent == 0 ? 0 : (sent - samples.Count) * 100.0 / sent;
        if (samples.Count == 0)
        {
            return new PingResult(null, null, loss);
        }

        double? jitter = null;
        if (samples.Count > 1)
        {
            double sum = 0;
            for (var i = 1; i < samples.Count; i++)
            {
                sum += Math.Abs(samples[i] - samples[i - 1]);
            }

            jitter = sum / (samples.Count - 1);
        }

        return new PingResult(samples.Average(), jitter, loss);
    }
}
