using System.Globalization;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Hardware;
using GameOptimizer.Tweaks.SystemOps;

namespace GameOptimizer.Tweaks.Cpu;

/// <summary>
/// Switches to High / Ultimate Performance through powrprof, preserves Balanced on AMD Dual-CCD X3D
/// and Intel Hybrid CPUs (Thread Director), and applies Modern Standby Best Performance Overlay when
/// supported. The backup identifies app-owned schemes by GUID so users can safely use any scheme name.
/// </summary>
public sealed class PowerPlanTweak : TweakBase
{
    public const string TweakId = "cpu.powerplan";
    public const string OwnedSchemeSuffix = " (Gaming Optimizer)";

    public PowerPlanTweak()
        : base(TweakId, TweakCategory.Cpu, RiskLevel.Safe, PresetLevel.Balanced, requiresReboot: false)
    {
    }

    public override PresetLevel GetMinPreset(HardwareProfile profile) =>
        profile.IsLaptop ? PresetLevel.Competitive : PresetLevel.Balanced;

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.IsLaptop && profile.OnBattery)
        {
            return No("Laptop đang chạy pin — giữ nguyên Power Plan để tránh hao pin và nóng máy. Cắm sạc rồi chạy lại.");
        }

        if (profile.Cpu.IsDualCcdX3D)
        {
            return No("Ryzen X3D hai CCD cần Balanced plan để driver AMD đưa game vào CCD có 3D V-Cache — giữ nguyên.");
        }

        return Ok();
    }

    public static Guid DesiredTemplate(HardwareProfile profile, UserPreset preset)
    {
        // AMD Dual-CCD X3D (7900X3D/7950X3D/9900X3D/9950X3D/7945HX3D/9955HX3D) and Intel Hybrid
        // (12th–15th Gen / Core Ultra) must stay on Balanced so V-Cache CCD parking & Thread Director
        // P/E-core routing continue to work properly.
        if (profile.Cpu.IsDualCcdX3D || profile.Cpu.IsHybrid)
        {
            return PowerGuids.Balanced;
        }

        var aggressive = preset != UserPreset.Balanced;
        return aggressive && !profile.IsLaptop
            ? PowerGuids.UltimatePerformance
            : PowerGuids.HighPerformance;
    }

    public static string OwnedName(Guid template) =>
        (template == PowerGuids.UltimatePerformance ? "Ultimate Performance" : "High Performance") + OwnedSchemeSuffix;

    private static Guid OwnedSchemeId(Guid template) => template == PowerGuids.UltimatePerformance
        ? PowerGuids.AppUltimatePerformance
        : PowerGuids.AppHighPerformance;

    private static Guid? FindExisting(IReadOnlyList<PowerSchemeInfo> schemes, Guid template)
    {
        if (schemes.Any(s => s.Id == template))
        {
            return template;
        }

        if (template == PowerGuids.Balanced)
        {
            return null;
        }

        var ownedId = OwnedSchemeId(template);
        return schemes.FirstOrDefault(s => s.Id == ownedId
            && string.Equals(s.Name, OwnedName(template), StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private static string NameOf(IReadOnlyList<PowerSchemeInfo> schemes, Guid? id) =>
        schemes.FirstOrDefault(s => s.Id == id)?.Name ?? id?.ToString() ?? "?";

    private static string OverlayName(Guid? overlay)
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

    private static bool ShouldUseOverlay(TweakContext context) =>
        context.Services.Power.IsModernStandbySupported()
        && !context.Profile.Cpu.IsDualCcdX3D
        && !context.Profile.OnBattery;

    private static bool IsAcceptableScheme(IReadOnlyList<PowerSchemeInfo> schemes, Guid? active, Guid desired, bool modernStandby)
    {
        if (active is null)
        {
            return false;
        }

        if (desired == PowerGuids.Balanced)
        {
            return active.Value == PowerGuids.Balanced;
        }

        var exact = FindExisting(schemes, desired);
        if (exact is not null)
        {
            return active.Value == exact.Value;
        }

        // Fallback accepted: when Ultimate Performance is unavailable on this machine,
        // High Performance (built-in or app-owned) satisfies the tweak (#4 §4.1).
        if (desired == PowerGuids.UltimatePerformance)
        {
            var fallback = FindExisting(schemes, PowerGuids.HighPerformance);
            if (fallback is not null && active.Value == fallback.Value)
            {
                return true;
            }
        }

        // On Modern Standby S0ix systems that lock out legacy High/Ultimate plans,
        // Balanced + Best Performance Overlay is the valid configuration.
        if (modernStandby
            && active.Value == PowerGuids.Balanced
            && FindExisting(schemes, PowerGuids.HighPerformance) is null
            && FindExisting(schemes, PowerGuids.UltimatePerformance) is null)
        {
            return true;
        }

        return false;
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var power = context.Services.Power;
        var schemes = power.ListSchemes();
        var active = power.GetActiveScheme();
        var desired = DesiredTemplate(context.Profile, context.Preset);
        var useOverlay = ShouldUseOverlay(context);
        var schemeOk = IsAcceptableScheme(schemes, active, desired, useOverlay);

        if (useOverlay)
        {
            var overlay = power.GetActiveOverlayScheme();
            var overlayOk = overlay == PowerGuids.OverlayBestPerformance;
            return new TweakState(
                schemeOk && overlayOk,
                $"Đang dùng: {NameOf(schemes, active)} · Overlay: {OverlayName(overlay)}");
        }

        return new TweakState(schemeOk, $"Đang dùng: {NameOf(schemes, active)}");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var power = context.Services.Power;
        var active = power.GetActiveScheme();
        if (active is not null)
        {
            snapshot.Data["ActiveScheme"] = active.Value.ToString();
        }

        var template = DesiredTemplate(context.Profile, context.Preset);
        if (template != PowerGuids.Balanced)
        {
            var schemes = power.ListSchemes();
            var candidates = template == PowerGuids.UltimatePerformance ? new[] { template, PowerGuids.HighPerformance } : new[] { template };
            snapshot.OwnedPowerSchemeIds = candidates.Select(OwnedSchemeId)
                .Where(id => schemes.All(s => s.Id != id)).ToList();
        }

        if (ShouldUseOverlay(context))
        {
            var overlay = power.GetActiveOverlayScheme();
            if (overlay is not null)
            {
                snapshot.Data["ActiveOverlay"] = overlay.Value.ToString();
            }
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var power = context.Services.Power;
        var template = DesiredTemplate(context.Profile, context.Preset);
        var schemes = power.ListSchemes();
        var active = power.GetActiveScheme();
        var existing = FindExisting(schemes, template);
        var useOverlay = ShouldUseOverlay(context);
        var currentOverlay = useOverlay ? power.GetActiveOverlayScheme() : null;
        var needOverlay = useOverlay && currentOverlay != PowerGuids.OverlayBestPerformance;
        var owned = context.BaselineSnapshot?.OwnedPowerSchemeIds;

        var schemeAlreadyOk = existing is not null && active == existing;
        if (schemeAlreadyOk && !needOverlay)
        {
            if (!dryRun && !RemoveUnusedOwnedSchemes(power, owned, active))
            {
                return Result(TweakOutcome.Failed, "Không dọn được Power Plan mà app đã tạo.");
            }

            return Result(TweakOutcome.AlreadyOptimal, $"Đang dùng {NameOf(schemes, active)}.");
        }

        if (dryRun)
        {
            var planned = new List<PlannedChange>();
            if (!schemeAlreadyOk)
            {
                var targetName = existing is not null
                    ? NameOf(schemes, existing)
                    : template == PowerGuids.Balanced
                        ? "Balanced"
                        : OwnedName(template) + " — tạo mới";
                planned.Add(new PlannedChange("Power Plan", NameOf(schemes, active), targetName));
            }

            if (needOverlay)
            {
                planned.Add(new PlannedChange("Power Overlay (Modern Standby)", OverlayName(currentOverlay), "Best Performance"));
            }

            return Result(TweakOutcome.WouldApply, "Sẽ tối ưu Power Plan / Overlay.", planned);
        }

        if (active is null || (context.CapturedSnapshot is { } fresh && !fresh.Data.ContainsKey("ActiveScheme")))
        {
            return Result(TweakOutcome.Failed, "Không đọc được Power Plan gốc để khôi phục khi cần.");
        }

        // Direct callers can capture and revert using the same reserved IDs, while the orchestrator always supplies the saved baseline.
        owned ??= context.CapturedSnapshot is null ? CaptureSnapshot(context)?.OwnedPowerSchemeIds : null;
        var changes = new List<PlannedChange>();
        if (!schemeAlreadyOk)
        {
            var target = existing ?? (template == PowerGuids.Balanced ? (Guid?)null : CreateOwned(power, template, owned));
            if (target is null && template == PowerGuids.UltimatePerformance)
            {
                context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Warning, "Ultimate Performance không khả dụng — dùng High Performance.", Id));
                template = PowerGuids.HighPerformance;
                target = FindExisting(schemes, template) ?? CreateOwned(power, template, owned);
            }

            if (target is null)
            {
                if (!needOverlay)
                {
                    return Result(TweakOutcome.Skipped, "Máy không cho tạo plan High/Ultimate (thường gặp ở máy Modern Standby) — giữ Balanced.");
                }
            }
            else if (target != active)
            {
                if (!power.SetActiveScheme(target.Value))
                {
                    if (!needOverlay)
                    {
                        return Result(TweakOutcome.Failed, "Không kích hoạt được Power Plan.");
                    }

                    context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Warning, "Không đổi được Power Plan — áp dụng Best Performance Overlay.", Id));
                }
                else
                {
                    var finalSchemes = power.ListSchemes();
                    changes.Add(new PlannedChange("Power Plan", NameOf(schemes, active), NameOf(finalSchemes, target)));

                    if (!RemoveUnusedOwnedSchemes(power, owned, target))
                    {
                        return Result(TweakOutcome.Failed, "Đã chuyển Power Plan nhưng chưa dọn được bản app tạo trước đó.", changes);
                    }
                }
            }
        }

        if (needOverlay)
        {
            if (power.SetActiveOverlayScheme(PowerGuids.OverlayBestPerformance))
            {
                changes.Add(new PlannedChange("Power Overlay (Modern Standby)", OverlayName(currentOverlay), "Best Performance"));
            }
            else if (changes.Count == 0)
            {
                return Result(TweakOutcome.Failed, "Không đặt được Power Overlay Best Performance.");
            }
        }

        if (changes.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, $"Đang dùng {NameOf(schemes, active)}.");
        }

        return Result(TweakOutcome.Applied, "Đã tối ưu Power Plan.", changes);
    }

    private static Guid? CreateOwned(IPowerService power, Guid template, IReadOnlyCollection<Guid>? reserved)
    {
        var destination = OwnedSchemeId(template);
        if (reserved?.Contains(destination) != true)
        {
            return null;
        }

        var id = power.DuplicateScheme(template, destination);
        if (id is null)
        {
            return null;
        }

        if (!power.RenameScheme(id.Value, OwnedName(template)))
        {
            if (!power.DeleteScheme(id.Value))
            {
                throw new InvalidOperationException("Không thể đặt tên hoặc dọn bản Power Plan vừa tạo. Bản sao lưu vẫn còn để thử khôi phục.");
            }

            return null;
        }

        return id;
    }

    private static bool RemoveUnusedOwnedSchemes(IPowerService power, IReadOnlyCollection<Guid>? owned, Guid? active)
    {
        if (owned is null || owned.Count == 0)
        {
            return true;
        }

        var success = true;
        foreach (var scheme in power.ListSchemes())
        {
            if (scheme.Id != active && owned.Contains(scheme.Id))
            {
                success &= power.DeleteScheme(scheme.Id);
            }
        }

        return success;
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var power = context.Services.Power;
        var schemes = power.ListSchemes();
        var original = snapshot.Data.TryGetValue("ActiveScheme", out var text) && Guid.TryParse(text, out var g) ? g : (Guid?)null;
        var restoreTo = original is not null && schemes.Any(s => s.Id == original) ? original.Value : PowerGuids.Balanced;

        if (!power.SetActiveScheme(restoreTo))
        {
            return Result(TweakOutcome.Failed, "Không kích hoạt lại được Power Plan cũ.");
        }

        var cleanupComplete = RemoveUnusedOwnedSchemes(power, snapshot.OwnedPowerSchemeIds, restoreTo);
        if (snapshot.Data.TryGetValue("ActiveOverlay", out var overlayText) && Guid.TryParse(overlayText, out var origOverlay))
        {
            if (!power.SetActiveOverlayScheme(origOverlay))
            {
                return Result(TweakOutcome.Failed, "Đã khôi phục Power Plan nhưng không đặt lại được Power Overlay cũ.");
            }
        }

        if (!cleanupComplete)
        {
            return Result(TweakOutcome.Failed, "Đã khôi phục Power Plan cũ. Vẫn còn bản Power Plan do app tạo chưa dọn được.");
        }

        return Reverted($"Đã kích hoạt lại {NameOf(schemes, restoreTo)}.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Safe core unparking (CPMINCORES = 100%) + Aggressive Processor Boost (PERFBOOSTMODE = 2) on AC power.
/// Strictly guarded to Desktop + AC + non-Hybrid + non-Dual-CCD-X3D. Never disables CPU Idle.
/// </summary>
public sealed class CoreParkingTweak : TweakBase
{
    public const string TweakId = "cpu.coreparking";
    public const uint DesiredMinCores = 100;
    public const uint DesiredBoostMode = 2; // Aggressive

    public CoreParkingTweak()
        : base(TweakId, TweakCategory.Cpu, RiskLevel.Safe, PresetLevel.Competitive, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.IsLaptop)
        {
            return No("Chỉ áp dụng trên máy bàn (Desktop) để tránh tăng nhiệt độ và hao pin trên Laptop.");
        }

        if (profile.OnBattery)
        {
            return No("Đang chạy pin — giữ nguyên Core Parking và CPU Boost.");
        }

        if (profile.Cpu.IsDualCcdX3D)
        {
            return No("Ryzen X3D hai CCD cần Core Parking hoạt động để driver AMD đưa game vào CCD 3D V-Cache — bỏ qua.");
        }

        if (profile.Cpu.IsHybrid)
        {
            return No("CPU Intel Hybrid (P+E core) cần Core Parking để Intel Thread Director định tuyến đúng nhân — bỏ qua.");
        }

        return Ok();
    }

    private static string DescribeBoost(uint? value) => value switch
    {
        0 => "Disabled (0)",
        1 => "Enabled (1)",
        2 => "Aggressive (2)",
        3 => "Efficient Enabled (3)",
        4 => "Efficient Aggressive (4)",
        null => "?",
        _ => value.Value.ToString(CultureInfo.InvariantCulture),
    };

    public override TweakState GetCurrentState(TweakContext context)
    {
        var power = context.Services.Power;
        var active = power.GetActiveScheme();
        if (active is null)
        {
            return new TweakState(false, "Không đọc được Power Plan");
        }

        var minCores = power.ReadAcValueIndex(active.Value, PowerGuids.SubProcessor, PowerGuids.ProcessorCoreParkingMinCores);
        var boostMode = power.ReadAcValueIndex(active.Value, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode);
        if (minCores is null && boostMode is null)
        {
            return new TweakState(false, "Plan hiện tại không hỗ trợ thiết lập Core Parking / Boost");
        }

        var coresOk = minCores is null || minCores == DesiredMinCores;
        var boostOk = boostMode is null || boostMode == DesiredBoostMode;
        var coresText = minCores is null ? "?" : $"{minCores.Value}%";
        return new TweakState(coresOk && boostOk, $"Min Unparked (AC): {coresText} · Boost: {DescribeBoost(boostMode)}");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var power = context.Services.Power;
        var active = power.GetActiveScheme();
        if (active is not null)
        {
            CaptureAcPowerValue(context, snapshot, active.Value, PowerGuids.SubProcessor, PowerGuids.ProcessorCoreParkingMinCores);
            CaptureAcPowerValue(context, snapshot, active.Value, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode);
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var power = context.Services.Power;
        var active = power.GetActiveScheme();
        if (active is null)
        {
            return Result(TweakOutcome.Failed, "Không đọc được Power Plan đang dùng.");
        }

        var minCores = GetCapturedAcPowerValue(context, active.Value, PowerGuids.SubProcessor, PowerGuids.ProcessorCoreParkingMinCores);
        var boostMode = GetCapturedAcPowerValue(context, active.Value, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode);
        if (minCores is null && boostMode is null)
        {
            return Result(TweakOutcome.Skipped, "Plan hiện tại không có thiết lập Core Parking / Processor Boost.");
        }

        var changes = new List<PlannedChange>();
        var needCores = minCores is not null && minCores != DesiredMinCores;
        var needBoost = boostMode is not null && boostMode != DesiredBoostMode;

        if (needCores)
        {
            changes.Add(new PlannedChange("Power Plan › Core Parking Min Cores (AC)", $"{minCores!.Value}%", $"{DesiredMinCores}%"));
        }

        if (needBoost)
        {
            changes.Add(new PlannedChange("Power Plan › Processor Boost Mode (AC)", DescribeBoost(boostMode), DescribeBoost(DesiredBoostMode)));
        }

        if (changes.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "Core Parking và Processor Boost đã tối ưu.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ mở khóa Core Parking và đặt CPU Boost Aggressive.", changes);
        }

        var ok = true;
        if (needCores)
        {
            ok &= power.WriteAcValueIndex(active.Value, PowerGuids.SubProcessor, PowerGuids.ProcessorCoreParkingMinCores, DesiredMinCores);
        }

        if (needBoost)
        {
            ok &= power.WriteAcValueIndex(active.Value, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode, DesiredBoostMode);
        }

        return ok
            ? Result(TweakOutcome.Applied, "Đã tối ưu Core Parking và Processor Boost (AC).", changes)
            : Result(TweakOutcome.Failed, "powrprof không ghi được một phần thiết lập CPU.", changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot) =>
        RevertAcPowerValues(context, snapshot, PowerGuids.SubProcessor,
            (PowerGuids.ProcessorCoreParkingMinCores, "MinCores"),
            (PowerGuids.ProcessorPerformanceBoostMode, "BoostMode"));

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

public sealed class PowerThrottlingTweak : RegistryTweakBase
{
    public const string TweakId = "cpu.powerthrottling";

    public PowerThrottlingTweak()
        : base(TweakId, TweakCategory.Cpu, RiskLevel.Safe, PresetLevel.Competitive, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.IsLaptop)
        {
            return No("Chỉ áp dụng trên máy bàn cắm điện (Desktop AC) — giữ Power Throttling trên Laptop để bảo vệ pin và nhiệt độ.");
        }

        if (profile.OnBattery)
        {
            return No("Đang chạy pin — giữ Power Throttling để tiết kiệm pin.");
        }

        if (profile.Cpu.IsHybrid)
        {
            return No("CPU Intel Hybrid (12th–15th Gen / Core Ultra) cần Power Throttling để Intel Thread Director định tuyến P/E-core — bỏ qua.");
        }

        return profile.Os.Build is > 0 and < 16299 ? No("Cần Windows 10 1709 trở lên.") : Ok();
    }

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.PowerThrottling, RegistryPaths.PowerThrottlingOff, RegValue.DWord(1)),
    };
}

public sealed class PrioritySeparationTweak : RegistryTweakBase
{
    public const string TweakId = "cpu.priority";

    /// <summary>0x26 = 10 01 10b: short quantum, variable, 3:1 foreground boost.</summary>
    public const long Target = 0x26;

    /// <summary>0x2 = client default, which resolves to short/variable/3:1 — equivalent.</summary>
    public const long ClientDefault = 0x2;

    public PrioritySeparationTweak()
        : base(TweakId, TweakCategory.Cpu, RiskLevel.Safe, PresetLevel.Balanced, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.PriorityControl, RegistryPaths.Win32PrioritySeparation, RegValue.DWord(Target)),
    };

    protected override bool IsEquivalent(RegistryTarget target, RegValue? current) =>
        current?.AsNumber is Target or ClientDefault;
}

public sealed class GameModeTweak : RegistryTweakBase
{
    public const string TweakId = "cpu.gamemode";

    public GameModeTweak()
        : base(TweakId, TweakCategory.Cpu, RiskLevel.Safe, PresetLevel.Balanced, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.Os.Build is > 0 and < 15063 ? No("Game Mode cần Windows 10 1703 trở lên.") : Ok();

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.GameBar, RegistryPaths.AutoGameModeEnabled, RegValue.DWord(1)),
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.GameBar, RegistryPaths.AllowAutoGameMode, RegValue.DWord(1)),
    };

    // Missing value = Windows default, which is ON since 1903.
    protected override bool IsEquivalent(RegistryTarget target, RegValue? current) =>
        current is null || current.AsNumber == 1;
}

public sealed class GlobalTimerResolutionTweak : RegistryTweakBase
{
    public const string TweakId = "cpu.globaltimer";

    public GlobalTimerResolutionTweak()
        : base(TweakId, TweakCategory.Cpu, RiskLevel.Moderate, PresetLevel.Competitive, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.Os.Build < 22621)
        {
            return No("Chỉ cần thiết trên Windows 11 22H2 (build 22621) trở lên.");
        }

        if (profile.OnBattery)
        {
            return No("Đang chạy pin — bỏ qua Global Timer Resolution để tiết kiệm pin.");
        }

        return Ok();
    }

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.SessionManagerKernel, RegistryPaths.GlobalTimerResolutionRequests, RegValue.DWord(1)),
    };
}

/// <summary>
/// CPU Turbo Boost off (part of the "Siêu mát" preset): Processor performance boost mode = Disabled (0) on AC, in the active plan. On laptops whose CPU and
/// GPU share heat pipes, holding the CPU at base clock leaves thermal headroom for the GPU (steadier clocks / 1% low,
/// quieter fans); CPU-bound games lose FPS. CustomOnly — a trade-off the user measures (load test, Trước/Sau table).
/// Same setting WinTuner's "Mát &amp; Game" uses, but with the original value snapshotted and restored exactly.
/// </summary>
public sealed class LaptopCoolTweak : PowerSettingTweakBase
{
    public const string TweakId = "cpu.laptopcool";
    public const uint BoostDisabled = 0;

    public LaptopCoolTweak()
        : base(
            TweakId,
            TweakCategory.Cpu,
            RiskLevel.Safe,
            PresetLevel.CustomOnly,
            PowerGuids.SubProcessor,
            PowerGuids.ProcessorPerformanceBoostMode,
            desired: BoostDisabled,
            label: "Turbo Boost CPU")
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.IsLaptop
            ? Ok()
            : No("Chỉ dành cho Laptop (CPU và GPU dùng chung tản nhiệt). Máy bàn dùng mục Core Parking & CPU Boost.");

    protected override string Describe(uint? value) => value switch
    {
        0 => "Tắt (0)",
        1 => "Bật (1)",
        2 => "Bật · Aggressive (2)",
        3 => "Bật · Efficient Enabled (3)",
        4 => "Bật · Efficient Aggressive (4)",
        null => "?",
        _ => value.Value.ToString(CultureInfo.InvariantCulture),
    };
}

/// <summary>
/// Opt-in Advanced toggle disabling Spectre v2 / Meltdown software CPU mitigations
/// (FeatureSettingsOverride = 3, FeatureSettingsOverrideMask = 3). Biggest real CPU-bound FPS gain
/// on Intel 6th–11th Gen and AMD Zen 1–2; 0–2% on modern hardware-mitigated CPUs. Security trade-off.
/// </summary>
public sealed class CpuMitigationsTweak : RegistryTweakBase
{
    public const string TweakId = "cpu.mitigations";

    public CpuMitigationsTweak()
        : base(TweakId, TweakCategory.Cpu, RiskLevel.Advanced, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        HardwareRules.IsLegacyMitigationCpu(profile.Cpu)
            ? Ok()
            : No("CPU đã có giảm thiểu phần cứng — lợi ích ~0–2%, không đáng đánh đổi bảo mật");

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.MemoryManagement, RegistryPaths.FeatureSettingsOverride, RegValue.DWord(3)),
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.MemoryManagement, RegistryPaths.FeatureSettingsOverrideMask, RegValue.DWord(3)),
    };
}

/// <summary>
/// Disables Windows Dynamic Tick (bcdedit disabledynamictick yes) on Desktop AC systems for steadier
/// kernel timer/DPC pacing. Never allowed on laptops or battery power.
/// </summary>
public sealed class DynamicTickTweak : TweakBase
{
    public const string TweakId = "cpu.dynamictick";
    public const string BcdKey = "disabledynamictick";

    public DynamicTickTweak()
        : base(TweakId, TweakCategory.Cpu, RiskLevel.Advanced, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.IsLaptop)
        {
            return No("Chỉ áp dụng trên máy bàn cắm điện (Desktop AC) — tắt Dynamic Tick trên Laptop gây hao pin và tăng nhiệt.");
        }

        if (profile.OnBattery)
        {
            return No("Đang chạy pin — giữ nguyên Dynamic Tick.");
        }

        return Ok();
    }

    public static bool IsDisabledValue(string? value) =>
        BcdValueHelper.IsAffirmative(value);

    public override TweakState GetCurrentState(TweakContext context)
    {
        var current = context.Services.SystemCommands.ReadBcdValue(BcdKey);
        return IsDisabledValue(current)
            ? new TweakState(true, "Dynamic Tick: Tắt (disabledynamictick = yes)")
            : new TweakState(false, current is null ? "Dynamic Tick: Mặc định Windows" : $"disabledynamictick = {current}");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var current = BcdValueHelper.NormalizeYesNo(context.Services.SystemCommands.ReadBcdValue(BcdKey));
        if (!string.IsNullOrWhiteSpace(current))
        {
            snapshot.Data["PrevValue"] = current;
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var cmd = context.Services.SystemCommands;
        var current = cmd.ReadBcdValue(BcdKey);
        if (IsDisabledValue(current))
        {
            return Result(TweakOutcome.AlreadyOptimal, "Dynamic Tick đã được cấu hình tắt.");
        }

        var change = new PlannedChange($"BCDEdit › {BcdKey}", current ?? "(chưa đặt / mặc định)", "yes");
        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ tắt Dynamic Tick trong BCD (cần khởi động lại).", change);
        }

        if (!TrySuspendBitLockerIfNeeded(context, out var bitLockerError))
        {
            return Result(TweakOutcome.Failed, bitLockerError!, change);
        }

        return cmd.SetBcdValue(BcdKey, "yes")
            ? Result(TweakOutcome.Applied, "Đã đặt disabledynamictick = yes (cần khởi động lại).", change)
            : Result(TweakOutcome.Failed, "Không ghi được BCDEdit disabledynamictick (cần quyền Administrator).", change);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var cmd = context.Services.SystemCommands;
        if (!TrySuspendBitLockerIfNeeded(context, out var bitLockerError))
        {
            return Result(TweakOutcome.Failed, bitLockerError!);
        }

        var normalizedPrev = snapshot.Data.TryGetValue("PrevValue", out var prev)
            ? BcdValueHelper.NormalizeYesNo(prev)
            : null;
        var ok = !string.IsNullOrWhiteSpace(normalizedPrev)
            ? cmd.SetBcdValue(BcdKey, normalizedPrev)
            : cmd.DeleteBcdValue(BcdKey);

        return ok
            ? Reverted("Đã khôi phục cấu hình Dynamic Tick gốc (cần khởi động lại).")
            : Result(TweakOutcome.Failed, "Không khôi phục được BCDEdit disabledynamictick.");
    }

    private bool TrySuspendBitLockerIfNeeded(TweakContext context, out string? error)
    {
        error = null;
        var cmd = context.Services.SystemCommands;
        var status = cmd.IsSystemDriveBitLockerProtected();
        if (status == false)
        {
            return true;
        }

        if (status is null)
        {
            context.Log.Write(new LogEntry(
                DateTime.Now,
                LogLevel.Warning,
                "Không xác định được trạng thái BitLocker — thử tạm dừng BitLocker cho 1 lần khởi động lại trước khi ghi BCD...",
                Id));
            if (!cmd.SuspendSystemDriveBitLocker(1))
            {
                error = "Không xác định được trạng thái BitLocker — hủy ghi BCD";
                return false;
            }

            return true;
        }

        context.Log.Write(new LogEntry(
            DateTime.Now,
            LogLevel.Info,
            "Đang tạm dừng BitLocker trên ổ hệ điều hành cho 1 lần khởi động lại trước khi ghi BCD...",
            Id));
        if (!cmd.SuspendSystemDriveBitLocker(1))
        {
            error = "Ổ hệ điều hành đang bật BitLocker nhưng không tạm dừng được cho 1 lần khởi động lại — hủy ghi BCD để tránh yêu cầu Recovery Key.";
            return false;
        }

        return true;
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}
