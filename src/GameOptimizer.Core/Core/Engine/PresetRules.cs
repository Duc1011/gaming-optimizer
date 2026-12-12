using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Gpu;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// Which tweaks each preset runs, and which ones it must undo when switching to it. Siêu mát ↔ Cân bằng ↔ Esports is one
/// ladder, so a preset always lands on the same machine state whichever preset came before:
/// <list type="bullet">
/// <item><b>Esports</b> = Cân bằng + the Max-FPS items (Competitive level for this hardware).</item>
/// <item><b>Cân bằng</b> = the safe items (Balanced level).</item>
/// <item><b>Siêu mát</b> = Cân bằng minus <see cref="HeatTweaks"/> plus <see cref="CoolTweaks"/> (CPU Turbo Boost off).</item>
/// <item>Switching to one of them undoes every item the app applied for another ladder preset that the target does not run
/// (<see cref="ConflictsToUndo"/>). Which items those are depends on the hardware — e.g. the power plan is a Cân bằng item on
/// a desktop but an Esports item on a laptop, AMD shader cache is Esports-only — so the set is computed, not listed.</item>
/// <item><b>Tùy chỉnh</b>: exactly what the user ticks, nothing undone automatically.</item>
/// </list>
/// Going down never asks for a reboot: an undone reboot-bound item gets its original value back now and stops applying at
/// the next normal restart. Going up asks for a reboot only for items that are not already in effect
/// (see <see cref="AppStateRecorder.RecordApply"/>).
/// </summary>
public static class PresetRules
{
    /// <summary>Items that add heat: never part of Siêu mát (whatever their level on this hardware).</summary>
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

    /// <summary>The three presets that form the ladder (Tùy chỉnh is outside it).</summary>
    public static readonly IReadOnlyList<UserPreset> Ladder = new[] { UserPreset.Cool, UserPreset.Balanced, UserPreset.Competitive };

    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    public static bool InPreset(ITweak tweak, PresetLevel min, UserPreset preset, IReadOnlyCollection<string>? customSelection) =>
        preset switch
        {
            UserPreset.Cool => CoolTweaks.Contains(tweak.Id) || (min == PresetLevel.Balanced && !HeatTweaks.Contains(tweak.Id)),
            UserPreset.Balanced => min == PresetLevel.Balanced && !CoolTweaks.Contains(tweak.Id),
            UserPreset.Competitive => min <= PresetLevel.Competitive && !CoolTweaks.Contains(tweak.Id),
            _ => customSelection?.Contains(tweak.Id) ?? min <= PresetLevel.Competitive,
        };

    /// <summary>
    /// Tweaks that, if the app applied them earlier, are reverted when <paramref name="preset"/> is applied on this
    /// hardware: in some ladder preset but not in the target. Empty for Tùy chỉnh.
    /// </summary>
    public static IReadOnlySet<string> ConflictsToUndo(IEnumerable<ITweak> catalog, HardwareProfile profile, UserPreset preset)
    {
        if (!Ladder.Contains(preset))
        {
            return None;
        }

        var undo = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tweak in catalog)
        {
            PresetLevel min;
            try
            {
                min = tweak.GetMinPreset(profile);
            }
            catch
            {
                continue;
            }

            if (!InPreset(tweak, min, preset, null) && Ladder.Any(p => InPreset(tweak, min, p, null)))
            {
                undo.Add(tweak.Id);
            }
        }

        return undo;
    }

    /// <summary>Ids of conflicting tweaks that are still applied (present in the backup).</summary>
    public static IReadOnlyList<string> PendingUndo(
        IEnumerable<ITweak> catalog, HardwareProfile profile, UserPreset preset, IEnumerable<string>? backedUpIds)
    {
        if (backedUpIds is null)
        {
            return Array.Empty<string>();
        }

        var undo = ConflictsToUndo(catalog, profile, preset);
        return backedUpIds.Where(undo.Contains).Distinct(StringComparer.Ordinal).ToList();
    }
}
