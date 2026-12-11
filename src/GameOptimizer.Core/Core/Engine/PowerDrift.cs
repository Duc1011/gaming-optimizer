using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using GameOptimizer.Tweaks.Cpu;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// The power settings the app left behind after its last run that touched power tweaks: active plan, overlay
/// ("power mode" slider), CPU boost mode and maximum processor state (AC values of the active plan).
/// </summary>
public sealed record PowerFingerprint(
    Guid? Scheme,
    Guid? Overlay,
    uint? BoostModeAc,
    uint? MaxProcessorStateAc,
    PowerSource Source);

/// <summary>
/// Detects when another program (WinTuner, ThrottleStop, the laptop vendor's control center…) changed those settings
/// after the app optimized them — otherwise the user only sees an unexplained "chưa áp dụng" on the power tweaks.
/// </summary>
public static class PowerDrift
{
    /// <summary>Tweaks whose result lives in the power settings tracked above.</summary>
    public static readonly IReadOnlySet<string> PowerTweakIds = new HashSet<string>(StringComparer.Ordinal)
    {
        PowerPlanTweak.TweakId, CoreParkingTweak.TweakId, LaptopCoolTweak.TweakId,
    };

    /// <summary>Process names (without .exe) of tools known to rewrite CPU power settings.</summary>
    public static readonly IReadOnlyDictionary<string, string> KnownPowerTools =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["WinTuner"] = "WinTuner",
            ["ThrottleStop"] = "ThrottleStop",
            ["ProcessLasso"] = "Process Lasso",
            ["ParkControl"] = "ParkControl",
            ["QuickCPU"] = "QuickCPU",
        };

    public static PowerFingerprint? Capture(IPowerService power, INativeSystem native)
    {
        try
        {
            var scheme = power.GetActiveScheme();
            uint? boost = null;
            uint? maxState = null;
            if (scheme is not null)
            {
                boost = power.ReadAcValueIndex(scheme.Value, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode);
                maxState = power.ReadAcValueIndex(scheme.Value, PowerGuids.SubProcessor, PowerGuids.ProcessorMaxState);
            }

            return new PowerFingerprint(scheme, power.GetActiveOverlayScheme(), boost, maxState, native.GetCurrentPowerSource());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Human-readable differences. The overlay is tracked per power source by Windows, so it is only compared when
    /// both readings were taken on the same source (unplugging is not "another program").
    /// </summary>
    public static IReadOnlyList<string> Describe(PowerFingerprint expected, PowerFingerprint current, Func<Guid?, string> schemeName)
    {
        var changes = new List<string>();
        if (expected.Scheme != current.Scheme)
        {
            changes.Add($"Power Plan: {schemeName(expected.Scheme)} → {schemeName(current.Scheme)}");
        }
        else
        {
            if (expected.BoostModeAc != current.BoostModeAc)
            {
                changes.Add($"Turbo Boost CPU: {Boost(expected.BoostModeAc)} → {Boost(current.BoostModeAc)}");
            }

            if (expected.MaxProcessorStateAc != current.MaxProcessorStateAc)
            {
                changes.Add($"Giới hạn xung CPU tối đa: {Pct(expected.MaxProcessorStateAc)} → {Pct(current.MaxProcessorStateAc)}");
            }
        }

        if (expected.Source == current.Source && expected.Overlay != current.Overlay)
        {
            changes.Add($"Chế độ nguồn (overlay): {Diagnostics.DiagnosticService.FormatOverlay(expected.Overlay)} → {Diagnostics.DiagnosticService.FormatOverlay(current.Overlay)}");
        }

        return changes;
    }

    public static IReadOnlyList<string> FindRunningPowerTools(IEnumerable<string> processNames) =>
        processNames
            .Select(n => KnownPowerTools.TryGetValue(n, out var display) ? display : null)
            .Where(n => n is not null)
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Banner text, or null when nothing drifted.</summary>
    public static string? BuildWarning(IReadOnlyList<string> changes, IReadOnlyList<string> runningTools)
    {
        if (changes.Count == 0)
        {
            return null;
        }

        var who = runningTools.Count > 0
            ? $"Có thể do {string.Join(", ", runningTools)} đang chạy."
            : "Thường do phần mềm của hãng laptop (đổi chế độ hiệu năng) hoặc một tool tinh chỉnh CPU.";
        return $"Cài đặt nguồn đã bị chương trình khác thay đổi sau lần tối ưu: {string.Join("; ", changes)}. {who} "
            + "Chỉ nên để một chương trình điều khiển nguồn CPU — bấm tối ưu lại nếu muốn dùng cài đặt của app.";
    }

    private static string Boost(uint? v) => v switch
    {
        0 => "Tắt",
        1 => "Bật",
        2 => "Aggressive",
        3 => "Efficient",
        4 => "Efficient Aggressive",
        null => "?",
        _ => v.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    private static string Pct(uint? v) => v is null ? "?" : $"{v}%";
}
