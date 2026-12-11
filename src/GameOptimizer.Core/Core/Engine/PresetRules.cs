using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Gpu;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// Which tweaks each preset runs, and which ones it must undo when switching to it.
/// <list type="bullet">
/// <item><b>Siêu mát (Cool)</b>: the safe Cân bằng items minus anything that adds heat, plus <see cref="CoolTweaks"/>
/// (CPU Turbo Boost off). Heat-adding tweaks the app applied earlier (High/Ultimate plan + Best Performance overlay,
/// core unparking, power-throttling off, 0.5 ms global timer, GPU max-performance, ULPS off, PCIe ASPM off) are reverted
/// from the backup, so the machine really runs cooler instead of only skipping them.</item>
/// <item><b>Cân bằng / Esports</b>: never run <see cref="CoolTweaks"/> and undo them (they cost FPS).</item>
/// <item><b>Tùy chỉnh</b>: exactly what the user ticks, nothing undone automatically.</item>
/// </list>
/// </summary>
public static class PresetRules
{
    public static readonly IReadOnlySet<string> HeatTweaks = new HashSet<string>(StringComparer.Ordinal)
    {
        PowerPlanTweak.TweakId,
        CoreParkingTweak.TweakId,
        PowerThrottlingTweak.TweakId,
        GlobalTimerResolutionTweak.TweakId,
        NvidiaPowerModeTweak.TweakId,
        AmdUlpsTweak.TweakId,
        PcieAspmTweak.TweakId,
    };

    public static readonly IReadOnlySet<string> CoolTweaks = new HashSet<string>(StringComparer.Ordinal)
    {
        LaptopCoolTweak.TweakId,
    };

    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    public static bool InPreset(ITweak tweak, PresetLevel min, UserPreset preset, IReadOnlyCollection<string>? customSelection) =>
        preset switch
        {
            UserPreset.Cool => CoolTweaks.Contains(tweak.Id) || (min == PresetLevel.Balanced && !HeatTweaks.Contains(tweak.Id)),
            UserPreset.Balanced => min == PresetLevel.Balanced && !CoolTweaks.Contains(tweak.Id),
            UserPreset.Competitive => min <= PresetLevel.Competitive && !CoolTweaks.Contains(tweak.Id),
            _ => customSelection?.Contains(tweak.Id) ?? min <= PresetLevel.Competitive,
        };

    /// <summary>Tweaks that, if the app applied them earlier, are reverted when this preset is applied.</summary>
    public static IReadOnlySet<string> ConflictsToUndo(UserPreset preset) => preset switch
    {
        UserPreset.Cool => HeatTweaks,
        UserPreset.Balanced or UserPreset.Competitive => CoolTweaks,
        _ => None,
    };

    /// <summary>Ids of conflicting tweaks that are still applied (present in the backup).</summary>
    public static IReadOnlyList<string> PendingUndo(UserPreset preset, IEnumerable<string>? backedUpIds) =>
        backedUpIds is null
            ? Array.Empty<string>()
            : backedUpIds.Where(ConflictsToUndo(preset).Contains).Distinct(StringComparer.Ordinal).ToList();
}
