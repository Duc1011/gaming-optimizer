using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Gpu;

namespace GameOptimizer.Tests;

/// <summary>
/// Siêu mát ↔ Cân bằng ↔ Esports is one ladder: the same preset always lands on the same machine state whichever
/// preset came before; going down never asks for a reboot; going up asks only for what is not already in effect.
/// </summary>
public sealed class PresetLadderTests
{
    private static readonly DateTime T0 = new(2026, 12, 12, 3, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Boot0 = T0.AddHours(-1);

    // Desktop with an 8 GB card and HAGS on; timer and power throttling exercise reboot-bound Esports transitions.
    private static TestEnvironment Rig() =>
        new(Profiles.Desktop(gpu: Profiles.Rtx3060Ti_8Gb, currentHagsEnabled: true));

    // App-created plan copies get a new GUID each time: compare plans by name.
    private static string MachineState(TestEnvironment env)
    {
        var text = env.Registry.Dump()
            + "\n" + string.Join("|", env.Power.AcValues.Where(k => k.Value != env.Power.DefaultAcValue).Select(k => $"{k.Key}={k.Value}").OrderBy(x => x))
            + "|active=" + env.Power.Active + "|overlay=" + env.Power.ActiveOverlay
            + "|schemes=" + string.Join(",", env.Power.Schemes.Values.OrderBy(n => n));
        foreach (var (id, name) in env.Power.Schemes)
        {
            text = text.Replace(id.ToString(), "<" + name + ">", StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }

    private static string Reach(params UserPreset[] path)
    {
        using var env = Rig();
        foreach (var preset in path)
        {
            env.Run(preset, dryRun: false);
        }

        return MachineState(env);
    }

    private static HardwareProfile[] AllRigs() => new[]
    {
        Profiles.Desktop(), Profiles.Desktop(gpu: Profiles.Rtx3060Ti_8Gb, currentHagsEnabled: true), Profiles.Desktop(gpu: Profiles.Rx6700Xt),
        Profiles.Desktop(cpu: "Intel(R) Core(TM) i7-14700K", hybrid: true), Profiles.RyzenLaptop(onBattery: false), Profiles.Laptop(onBattery: false),
    };

    private static IReadOnlySet<string> PlanOf(TestEnvironment env, UserPreset preset) =>
        env.Orchestrator.BuildPlan(env.Profile, preset).Where(p => p.InPreset).Select(p => p.Tweak.Id).ToHashSet(StringComparer.Ordinal);

    [Test]
    public void UndoSet_IsExactlyWhatOtherPresetsRunAndTheTargetDoesNot_OnEveryHardware()
    {
        foreach (var profile in AllRigs())
        {
            using var env = new TestEnvironment(profile);
            var ladder = PresetRules.Ladder.SelectMany(p => PlanOf(env, p)).ToHashSet(StringComparer.Ordinal);
            foreach (var preset in PresetRules.Ladder)
            {
                var expected = ladder.Where(id => !PlanOf(env, preset).Contains(id)).OrderBy(x => x);
                Assert.Equal(string.Join(",", expected), string.Join(",", PresetRules.ConflictsToUndo(env.Catalog, env.Profile, preset).OrderBy(x => x)),
                    $"{preset} on {profile.Cpu.Name} / {profile.PrimaryGpu?.Name}");
            }

            Assert.True(PlanOf(env, UserPreset.Balanced).All(PlanOf(env, UserPreset.Competitive).Contains), "Esports ⊇ Cân bằng");
            Assert.False(PlanOf(env, UserPreset.Cool).Any(PresetRules.HeatTweaks.Contains), "Siêu mát runs no heat item");
        }
    }

    [Test]
    public void EsportsRigHasRebootItems_SoTheLadderIsReallyExercised()
    {
        using var env = Rig();
        var undoBalanced = PresetRules.ConflictsToUndo(env.Catalog, env.Profile, UserPreset.Balanced);
        var esports = env.Orchestrator.BuildPlan(env.Profile, UserPreset.Competitive).Where(p => p.Selected).Select(p => p.Tweak).ToList();
        Assert.True(esports.Count(t => t.RequiresReboot && undoBalanced.Contains(t.Id)) >= 2, "several reboot-bound Esports-only items");
    }

    [Test]
    public void SamePreset_SameMachineState_WhicheverPresetCameBefore()
    {
        var balanced = Reach(UserPreset.Balanced);
        Assert.Equal(balanced, Reach(UserPreset.Competitive, UserPreset.Balanced), "Esports → Cân bằng = Cân bằng");
        Assert.Equal(balanced, Reach(UserPreset.Cool, UserPreset.Balanced), "Siêu mát → Cân bằng = Cân bằng");

        var cool = Reach(UserPreset.Cool);
        Assert.Equal(cool, Reach(UserPreset.Competitive, UserPreset.Cool), "Esports → Siêu mát = Siêu mát");
        Assert.Equal(cool, Reach(UserPreset.Balanced, UserPreset.Cool), "Cân bằng → Siêu mát = Siêu mát");

        var esports = Reach(UserPreset.Competitive);
        Assert.Equal(esports, Reach(UserPreset.Cool, UserPreset.Competitive), "Siêu mát → Esports = Esports");
        Assert.Equal(esports, Reach(UserPreset.Balanced, UserPreset.Competitive), "Cân bằng → Esports = Esports");
        Assert.Equal(esports, Reach(UserPreset.Competitive, UserPreset.Cool, UserPreset.Balanced, UserPreset.Competitive), "round trip");
    }

    [Test]
    public void EveryPath_EndsInTheSameState_OnEveryHardware()
    {
        foreach (var profile in AllRigs())
        {
            string ReachOn(params UserPreset[] path)
            {
                using var env = new TestEnvironment(profile);
                foreach (var preset in path)
                {
                    env.Run(preset, dryRun: false);
                }

                return MachineState(env);
            }

            foreach (var target in PresetRules.Ladder)
            {
                var direct = ReachOn(target);
                foreach (var from in PresetRules.Ladder.Where(p => p != target))
                {
                    Assert.Equal(direct, ReachOn(from, target), $"{from} → {target} on {profile.Cpu.Name} / {profile.PrimaryGpu?.Name}");
                }
            }
        }
    }

    [Test]
    public void EsportsThenBalanced_UndoesEsportsOnlyItems_AndShowsComplete()
    {
        using var env = Rig();
        env.Run(UserPreset.Competitive, dryRun: false);

        var report = env.Run(UserPreset.Balanced, dryRun: false);
        var backup = env.Backup.Load()!.Snapshots.Keys;
        Assert.False(backup.Any(id => !PlanOf(env, UserPreset.Balanced).Contains(id)), "only Cân bằng items left applied: " + string.Join(",", backup));
        Assert.True(report.Results.Any(r => r.Outcome == TweakOutcome.Reverted && r.TweakId == GlobalTimerResolutionTweak.TweakId), "timer undone");
        Assert.False(env.Power.Schemes.Values.Any(n => n.StartsWith("Ultimate", StringComparison.Ordinal)), "no unused Ultimate copy left behind");
        Assert.Equal(0, PresetRules.PendingUndo(env.Catalog, env.Profile, UserPreset.Balanced, backup).Count, "Cân bằng is complete");
        Assert.False(report.Results.Any(r => r.Outcome == TweakOutcome.Reverted && PlanOf(env, UserPreset.Balanced).Contains(r.TweakId)),
            "a Cân bằng item (e.g. the desktop power plan) is never undone just to be re-applied");
    }

    [Test]
    public void GoingDown_NeverAsksReboot_GoingUp_AsksOnlyForWhatIsNotInEffect()
    {
        using var env = Rig();
        var state = new AppState();
        var undoDown = PresetRules.ConflictsToUndo(env.Catalog, env.Profile, UserPreset.Cool);

        // 1. First time up to Esports: reboot needed.
        var first = env.Run(UserPreset.Competitive, dryRun: false);
        var rebootItems = first.Results.Where(r => r.Outcome == TweakOutcome.Applied && r.RebootRequired && undoDown.Contains(r.TweakId))
            .Select(r => r.TweakId).OrderBy(x => x).ToList();
        Assert.True(rebootItems.Count >= 2, "the rig applies several reboot-bound Esports-only items");
        AppStateRecorder.RecordApply(state, first, UserPreset.Competitive, null, env.Options, T0, Boot0);
        Assert.True(rebootItems.All(state.PendingRebootTweakIds.Contains), "Esports items wait for a reboot");
        Assert.Equal(RebootStatus.Pending, RebootTracker.Evaluate(state, Boot0, out _));

        // 2. The user restarts: everything in effect.
        var boot1 = T0.AddMinutes(10);
        Assert.Equal(RebootStatus.Completed, RebootTracker.Evaluate(state, boot1, out _));

        // 3. Down to Siêu mát: no reboot asked; the reboot items are deferred.
        AppStateRecorder.RecordApply(state, env.Run(UserPreset.Cool, dryRun: false), UserPreset.Cool, null, env.Options, T0.AddMinutes(20), boot1);
        Assert.Equal(0, state.PendingRebootTweakIds.Count, "going down never asks for a reboot");
        Assert.True(state.PendingRebootSinceUtc is null, "no pending flag");
        Assert.Equal(RebootStatus.Completed, RebootTracker.Evaluate(state, boot1, out _), "banner stays 'đã có hiệu lực', never 'cần khởi động lại'");
        Assert.Equal(string.Join(",", rebootItems), string.Join(",", state.DeferredRevertTweakIds.OrderBy(x => x)), "deferred until the next restart");

        // 4. Back up to Esports in the same session: still in effect → no reboot.
        AppStateRecorder.RecordApply(state, env.Run(UserPreset.Competitive, dryRun: false), UserPreset.Competitive, null, env.Options, T0.AddMinutes(30), boot1);
        Assert.Equal(0, state.PendingRebootTweakIds.Count, "nothing to wait for: the items never stopped applying");
        Assert.Equal(0, state.DeferredRevertTweakIds.Count);

        // 5. Down to Cân bằng, restart (now really gone), then up to Esports: reboot needed again.
        AppStateRecorder.RecordApply(state, env.Run(UserPreset.Balanced, dryRun: false), UserPreset.Balanced, null, env.Options, T0.AddMinutes(40), boot1);
        Assert.Equal(0, state.PendingRebootTweakIds.Count, "Cân bằng: no reboot either");
        var boot2 = T0.AddMinutes(50);
        Assert.Equal(RebootStatus.None, RebootTracker.Evaluate(state, boot2, out var changed));
        Assert.True(changed && state.DeferredRevertTweakIds.Count == 0, "after a restart the deferred items are gone for real");
        AppStateRecorder.RecordApply(state, env.Run(UserPreset.Competitive, dryRun: false), UserPreset.Competitive, null, env.Options, T0.AddMinutes(60), boot2);
        Assert.True(rebootItems.All(state.PendingRebootTweakIds.Contains), "up to Esports after a restart → reboot");
        Assert.Equal(RebootStatus.Pending, RebootTracker.Evaluate(state, boot2, out _));
    }

    [Test]
    public void UpThenDownBeforeAnyRestart_NothingPending_NothingDeferred()
    {
        using var env = Rig();
        var state = new AppState();
        AppStateRecorder.RecordApply(state, env.Run(UserPreset.Competitive, dryRun: false), UserPreset.Competitive, null, env.Options, T0, Boot0);
        AppStateRecorder.RecordApply(state, env.Run(UserPreset.Balanced, dryRun: false), UserPreset.Balanced, null, env.Options, T0.AddMinutes(5), Boot0);
        var balanced = PlanOf(env, UserPreset.Balanced);
        Assert.False(state.PendingRebootTweakIds.Any(id => !balanced.Contains(id)),
            "the undone Esports items never took effect and are back to original: " + string.Join(",", state.PendingRebootTweakIds));
        Assert.Equal(0, state.DeferredRevertTweakIds.Count);
    }

    [Test]
    public void Restore_AfterGoingDown_AsksRebootForTheDeferredItems()
    {
        using var env = Rig();
        var state = new AppState();
        AppStateRecorder.RecordApply(state, env.Run(UserPreset.Competitive, dryRun: false), UserPreset.Competitive, null, env.Options, T0, Boot0);
        var boot1 = T0.AddMinutes(10);
        RebootTracker.Evaluate(state, boot1, out _);
        AppStateRecorder.RecordApply(state, env.Run(UserPreset.Cool, dryRun: false), UserPreset.Cool, null, env.Options, T0.AddMinutes(20), boot1);
        var deferred = state.DeferredRevertTweakIds.ToList();
        Assert.True(deferred.Count > 0);

        var restore = env.Orchestrator.Restore(env.Profile, options: env.Options);
        AppStateRecorder.RecordRestore(state, restore, env.Orchestrator.Backup.HasBackup, env.Catalog, env.Options, T0.AddMinutes(30), boot1);
        Assert.True(deferred.All(state.PendingRebootTweakIds.Contains), "full restore: still-active items need a restart to be gone");
        Assert.Equal(0, state.DeferredRevertTweakIds.Count);
    }

    [Test]
    public void OldBuildRebootFlagFromAPresetSwitch_IsHealed_OnlyInThatCase()
    {
        var since = T0;
        AppState Make(UserPreset? preset) => new()
        {
            LastAppliedPreset = preset,
            PendingRebootSinceUtc = since,
            PendingRebootTweakIds = new() { GlobalTimerResolutionTweak.TweakId },
        };

        var cool = Make(UserPreset.Cool);
        Assert.True(AppStateRecorder.HealPresetSwitchRebootFlags(cool, Array.Empty<string>(), Boot0), "user's case: Esports → Siêu mát with an old build");
        Assert.Equal(0, cool.PendingRebootTweakIds.Count);
        Assert.True(cool.PendingRebootSinceUtc is null);
        Assert.True(cool.DeferredRevertTweakIds.Contains(GlobalTimerResolutionTweak.TweakId));

        Assert.False(AppStateRecorder.HealPresetSwitchRebootFlags(Make(null), Array.Empty<string>(), Boot0), "after a full Restore the reboot is real");
        Assert.False(AppStateRecorder.HealPresetSwitchRebootFlags(Make(UserPreset.Competitive), new[] { GlobalTimerResolutionTweak.TweakId }, Boot0),
            "still applied (Esports just turned it on) → the reboot is real");
        Assert.False(AppStateRecorder.HealPresetSwitchRebootFlags(Make(UserPreset.Cool), Array.Empty<string>(), T0.AddMinutes(5)), "already rebooted");
    }

    [Test]
    public void DryRun_OfADowngrade_ChangesNothing()
    {
        using var env = Rig();
        env.Run(UserPreset.Competitive, dryRun: false);
        var before = MachineState(env);
        var preview = env.Run(UserPreset.Cool, dryRun: true);
        Assert.Equal(before, MachineState(env), "preview never writes");
        Assert.True(preview.Results.Any(r => r.Outcome == TweakOutcome.WouldApply && r.Message.Contains("hoàn tác")), "preview lists the undo");
    }
}
