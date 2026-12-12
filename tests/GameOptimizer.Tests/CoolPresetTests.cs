using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Gpu;
using GameOptimizer.Tweaks.SystemOps;

namespace GameOptimizer.Tests;

/// <summary>
/// The four presets: Siêu mát → Cân bằng → Esports → Tùy chỉnh. Switching between them must really change the machine
/// (heat tweaks undone for Siêu mát, CPU boost re-enabled for Cân bằng / Esports) and Restore must still be exact.
/// </summary>
public sealed class CoolPresetTests
{
    private static IReadOnlyList<string> Selected(TestEnvironment env, UserPreset preset) =>
        env.Orchestrator.BuildPlan(env.Profile, preset).Where(p => p.Selected).Select(p => p.Tweak.Id).ToList();

    // Effective values: an explicit write of the default value is the same setting as "never written".
    private static string PowerState(TestEnvironment env) =>
        string.Join("|", env.Power.AcValues.Where(k => k.Value != env.Power.DefaultAcValue).OrderBy(k => k.Key.ToString()).Select(k => $"{k.Key}={k.Value}"))
        + "|active=" + env.Power.Active + "|overlay=" + env.Power.ActiveOverlay
        + "|schemes=" + string.Join(",", env.Power.Schemes.Keys.OrderBy(g => g));

    private static TestEnvironment LaptopOnAc()
    {
        var env = new TestEnvironment(Profiles.RyzenLaptop(onBattery: false));
        env.Power.AcValues[(env.Power.Active, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode)] = 2;
        return env;
    }

    [Test]
    public void Plans_CoolHasBoostOffAndSafeItems_NoHeatItems_OtherPresetsNeverBoostOff()
    {
        using var env = LaptopOnAc();
        var cool = Selected(env, UserPreset.Cool);
        Assert.True(cool.Contains(LaptopCoolTweak.TweakId), "Siêu mát turns CPU boost off");
        Assert.True(cool.Contains(GameDvrTweak.TweakId) && cool.Contains(VisualEffectsTweak.TweakId), "keeps the safe Cân bằng items");
        Assert.False(cool.Any(PresetRules.HeatTweaks.Contains), "no heat-adding item: " + string.Join(",", cool.Where(PresetRules.HeatTweaks.Contains)));

        Assert.False(Selected(env, UserPreset.Balanced).Contains(LaptopCoolTweak.TweakId), "Cân bằng keeps boost");
        Assert.False(Selected(env, UserPreset.Competitive).Contains(LaptopCoolTweak.TweakId), "Esports keeps boost");
        Assert.True(Selected(env, UserPreset.Competitive).Contains(PowerPlanTweak.TweakId), "Esports still switches the power plan on a laptop");
    }

    [Test]
    public void EsportsThenCool_RevertsHeatTweaks_AppliesBoostOff_ThenRestoreIsExact()
    {
        using var env = LaptopOnAc();
        var registryBefore = env.Registry.Dump();
        var powerBefore = PowerState(env);
        var originalScheme = env.Power.Active;

        env.Run(UserPreset.Competitive, dryRun: false);
        Assert.True(env.Power.Active != originalScheme, "Esports switched to High Performance");

        var cool = env.Run(UserPreset.Cool, dryRun: false);
        var undo = cool.Results.Single(r => r.TweakId == PowerPlanTweak.TweakId);
        Assert.Equal(TweakOutcome.Reverted, undo.Outcome, "High Performance undone by Siêu mát");
        Assert.Equal(originalScheme, env.Power.Active, "back on the user's own plan");
        Assert.Equal(0u, env.Power.ReadAcValueIndex(originalScheme, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode), "boost off on that plan");

        var backup = env.Backup.Load()!;
        Assert.False(backup.Snapshots.Keys.Any(PresetRules.HeatTweaks.Contains), "heat tweaks left the backup");
        Assert.True(backup.Snapshots.ContainsKey(LaptopCoolTweak.TweakId), "boost-off is backed up");

        var restore = env.Orchestrator.Restore(env.Profile, options: env.Options);
        Assert.Equal(0, restore.Count(TweakOutcome.Failed), "restore clean");
        Assert.Equal(powerBefore, PowerState(env), "power settings exactly as before Esports");
        Assert.Equal(registryBefore, env.Registry.Dump(), "registry exactly as before");
    }

    [Test]
    public void CoolThenBalanced_TurnsBoostBackOn_WithOriginalValue()
    {
        using var env = LaptopOnAc();
        var scheme = env.Power.Active;
        env.Run(UserPreset.Cool, dryRun: false);
        Assert.Equal(0u, env.Power.ReadAcValueIndex(scheme, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode));

        var balanced = env.Run(UserPreset.Balanced, dryRun: false);
        Assert.Equal(TweakOutcome.Reverted, balanced.Results.Single(r => r.TweakId == LaptopCoolTweak.TweakId).Outcome, "boost-off undone");
        Assert.Equal(2u, env.Power.ReadAcValueIndex(scheme, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode), "original Aggressive back");
        Assert.False(env.Backup.Load()!.Snapshots.ContainsKey(LaptopCoolTweak.TweakId), "no longer in the backup");
    }

    [Test]
    public void DryRunCool_AfterEsports_OnlyReportsTheUndo_ChangesNothing()
    {
        using var env = LaptopOnAc();
        env.Run(UserPreset.Competitive, dryRun: false);
        var power = PowerState(env);
        var registry = env.Registry.Dump();
        var backup = JsonBackupStore.Serialize(env.Backup.Load()!);

        var preview = env.Run(UserPreset.Cool, dryRun: true);
        var undo = preview.Results.Single(r => r.TweakId == PowerPlanTweak.TweakId);
        Assert.Equal(TweakOutcome.WouldApply, undo.Outcome);
        Assert.True(undo.Message.Contains("hoàn tác", StringComparison.Ordinal), undo.Message);
        Assert.Equal(power, PowerState(env), "power untouched");
        Assert.Equal(registry, env.Registry.Dump(), "registry untouched");
        Assert.Equal(backup, JsonBackupStore.Serialize(env.Backup.Load()!), "backup untouched");
    }

    [Test]
    public void Desktop_EsportsThenCool_RevertedRebootTweak_IsDeferred_NoRebootAsked_AndPresetRecorded()
    {
        using var env = new TestEnvironment();
        env.Run(UserPreset.Competitive, dryRun: false);
        Assert.True(env.Backup.Load()!.Snapshots.ContainsKey(PowerThrottlingTweak.TweakId), "Esports applied power-throttling off (reboot)");

        var state = new AppState();
        var report = env.Run(UserPreset.Cool, dryRun: false);
        AppStateRecorder.RecordApply(state, report, UserPreset.Cool, null, env.Options, DateTime.UtcNow);
        Assert.Equal(UserPreset.Cool, state.LastAppliedPreset, "reverting counts as a change");
        Assert.False(state.PendingRebootTweakIds.Contains(PowerThrottlingTweak.TweakId), "going down never asks for a reboot");
        Assert.True(state.DeferredRevertTweakIds.Contains(PowerThrottlingTweak.TweakId), "original value back, stops applying at the next restart");
    }

    [Test]
    public void Progress_CoolSelectedWhileEsportsHeatTweaksApplied_IsNotComplete()
    {
        using var env = LaptopOnAc();
        env.Run(UserPreset.Competitive, dryRun: false);
        var plan = env.Orchestrator.BuildPlan(env.Profile, UserPreset.Cool);
        var pendingUndo = PresetRules.PendingUndo(env.Catalog, env.Profile, UserPreset.Cool, env.Backup.Load()!.Snapshots.Keys);
        Assert.True(pendingUndo.Count > 0, "heat tweaks still applied");

        var progress = PresetProgress.Compute(plan, _ => true, null, pendingUndo.Count);
        Assert.False(progress.IsComplete, "cannot say 'Đã chạy mát' while High Performance is still on");
        Assert.True(progress.StatusText.StartsWith("Cần hoàn tác", StringComparison.Ordinal), progress.StatusText);
        Assert.True(progress.Summary.Contains("cần hoàn tác", StringComparison.Ordinal), progress.Summary);
        Assert.True(PresetProgress.Compute(plan, _ => true).IsComplete, "without pending undo it is complete");
    }

    [Test]
    public void CustomPreset_NeverUndoesAnything()
    {
        using var env = LaptopOnAc();
        Assert.Equal(0, PresetRules.ConflictsToUndo(env.Catalog, env.Profile, UserPreset.Custom).Count);
        Assert.Equal(0, PresetRules.PendingUndo(env.Catalog, env.Profile, UserPreset.Custom, new[] { PowerPlanTweak.TweakId, LaptopCoolTweak.TweakId }).Count);
    }

    // Regression (real log 2026-12-12): Siêu mát → Cân bằng on a Ryzen laptop undid "Turbo Boost off", but Cân bằng has
    // no power tweak of its own, so the Siêu mát fingerprint (boost = Tắt) stayed and the app blamed "another program"
    // for its own undo: "Turbo Boost CPU: Tắt → Aggressive".
    [Test]
    public void CoolThenBalanced_OwnUndoIsNeverReportedAsDrift()
    {
        using var env = LaptopOnAc();
        var state = new AppState();
        string[] Reverted(RunReport r) => r.Results.Where(x => x.Outcome == TweakOutcome.Reverted).Select(x => x.TweakId).ToArray();
        string[] Backed() => env.Backup.Load()?.Snapshots.Keys.ToArray() ?? Array.Empty<string>();

        var cool = env.Run(UserPreset.Cool, dryRun: false);
        AppStateRecorder.RecordPowerFingerprint(state, Selected(env, UserPreset.Cool), Reverted(cool), Backed(),
            PowerDrift.Capture(env.Power, env.Native), dryRun: false);
        Assert.Equal(0u, state.PowerAfterApply!.BoostModeAc, "Siêu mát recorded boost off");

        var balancedPlan = Selected(env, UserPreset.Balanced);
        var balanced = env.Run(UserPreset.Balanced, dryRun: false);
        Assert.True(Reverted(balanced).Contains(LaptopCoolTweak.TweakId), "Cân bằng undid boost off");
        AppStateRecorder.RecordPowerFingerprint(state, balancedPlan, Reverted(balanced), Backed(),
            PowerDrift.Capture(env.Power, env.Native), dryRun: false);

        var current = PowerDrift.Capture(env.Power, env.Native)!;
        var drift = state.PowerAfterApply is null
            ? new List<string>()
            : PowerDrift.Describe(state.PowerAfterApply, current, _ => "?").ToList();
        Assert.Equal(0, drift.Count, "no drift right after our own preset switch: " + string.Join("; ", drift));
        if (!balancedPlan.Any(PowerDrift.PowerTweakIds.Contains))
        {
            Assert.True(state.PowerAfterApply is null, "Cân bằng manages no power setting here → nothing to watch");
        }

        // A stale record left by an older build heals on the next Cân bằng optimize (nothing undone this time).
        state.PowerAfterApply = current with { BoostModeAc = 0 };
        var again = env.Run(UserPreset.Balanced, dryRun: false);
        AppStateRecorder.RecordPowerFingerprint(state, balancedPlan, Reverted(again), Backed(),
            PowerDrift.Capture(env.Power, env.Native), dryRun: false);
        if (!balancedPlan.Any(PowerDrift.PowerTweakIds.Contains))
        {
            Assert.True(state.PowerAfterApply is null, "stale record cleared by re-optimizing");
        }

        // A later change by another program is still caught when a preset does manage power (Esports).
        env.Run(UserPreset.Competitive, dryRun: false);
        AppStateRecorder.RecordPowerFingerprint(state, Selected(env, UserPreset.Competitive), Array.Empty<string>(), Backed(),
            PowerDrift.Capture(env.Power, env.Native), dryRun: false);
        env.Power.AcValues[(env.Power.Active, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode)] = 0;
        Assert.True(PowerDrift.Describe(state.PowerAfterApply!, PowerDrift.Capture(env.Power, env.Native)!, _ => "?").Count > 0,
            "vendor tool turning boost off after Esports is still reported");
    }
}
