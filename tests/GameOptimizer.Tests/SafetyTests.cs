using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;
using GameOptimizer.Tweaks.Gpu;

namespace GameOptimizer.Tests;

/// <summary>Dry-Run, backup/restore symmetry, fault isolation (AI.md §7).</summary>
public sealed class SafetyTests
{
    private static string[] SelectCompatibleTweaks(TestEnvironment env) =>
        env.AllIds.Where(id => id != HagsOffTweak.TweakId).ToArray();

    [Test]
    public void DryRun_AllTweaks_WritesNothingAnywhere()
    {
        using var env = new TestEnvironment();
        var oldFile = env.CreateOldFile(env.TempRoot, "old.tmp");
        var shader = env.CreateOldFile(env.ShaderRoot, "cache.bin");
        var regBefore = env.Registry.Dump();

        var report = env.Run(UserPreset.Custom, dryRun: true, custom: SelectCompatibleTweaks(env));

        Assert.Equal(0, env.Registry.WriteCount, "registry writes during dry-run");
        Assert.Equal(0, env.Power.Mutations, "power mutations during dry-run");
        Assert.Equal(0, env.Network.Mutations, "network mutations during dry-run");
        Assert.Equal(0, env.NvApi.Mutations, "nvapi mutations during dry-run");
        Assert.Equal(0, env.ServiceController.Mutations, "service mutations during dry-run");
        Assert.Equal(0, env.ScheduledTasks.Mutations, "scheduled task mutations during dry-run");
        Assert.Equal(0, env.LsaPrivileges.Mutations, "LSA privilege mutations during dry-run");
        Assert.Equal(0, env.SystemCommands.Mutations, "system command mutations during dry-run");
        Assert.Equal(0, env.Native.Purges, "standby purges during dry-run");
        Assert.Equal(0, env.Native.VisualEffectsCalls, "visual effects API calls during dry-run");
        Assert.Equal(0, env.Native.BroadcastCalls, "WM_SETTINGCHANGE broadcasts during dry-run");
        Assert.Equal(0, env.RestorePoint.Calls, "restore point during dry-run");
        Assert.Equal(regBefore, env.Registry.Dump(), "registry content changed");
        Assert.True(File.Exists(oldFile) && File.Exists(shader), "dry-run deleted files");
        Assert.False(File.Exists(Path.Combine(env.BackupDir, "baseline.json")), "dry-run wrote a backup");
        Assert.Equal(0, report.Count(TweakOutcome.Failed), "dry-run should not fail: " + string.Join(" | ", report.Results.Where(r => r.Outcome == TweakOutcome.Failed).Select(r => r.TweakId + ":" + r.Message)));
        Assert.True(report.Count(TweakOutcome.WouldApply) >= 10, "dry-run should preview changes");
        Assert.Contains(report.Results.SelectMany(r => r.Changes), c => c.Target.Contains("SystemResponsiveness"), "preview lists exact values");
    }

    [Test]
    public void DryRun_GuardBlocksTweakThatIgnoresDryRunFlag()
    {
        using var env = new TestEnvironment();
        var orchestrator = new TweakOrchestrator(new GameOptimizer.Core.Contracts.ITweak[] { new RogueTweak() }, env.Services, env.Backup, env.Log);
        var plan = orchestrator.BuildPlan(env.Profile, UserPreset.Balanced);
        var report = orchestrator.Apply(env.Profile, UserPreset.Balanced, plan, new ApplyOptions { DryRun = true });

        Assert.Equal(TweakOutcome.Failed, report.Results.Single().Outcome);
        Assert.Equal(0, env.Registry.WriteCount, "rogue write reached the registry");
        Assert.Throws<DryRunViolationException>(() =>
            env.Services.AsReadOnly().Registry.SetValue(RegHive.LocalMachine, "x", "y", RegValue.DWord(1)));
        Assert.Throws<DryRunViolationException>(() =>
            env.Services.AsReadOnly().ServiceController.SetStartType("DiagTrack", GameOptimizer.Core.Contracts.WindowsServiceStartType.Disabled));
        Assert.Throws<DryRunViolationException>(() =>
            env.Services.AsReadOnly().ScheduledTasks.SetEnabled(@"\Test", false));
        Assert.Throws<DryRunViolationException>(() =>
            env.Services.AsReadOnly().LsaPrivileges.GrantPrivilege("SeLockMemoryPrivilege"));
        Assert.Throws<DryRunViolationException>(() =>
            env.Services.AsReadOnly().SystemCommands.SetBcdValue("disabledynamictick", "yes"));
        Assert.Throws<DryRunViolationException>(() =>
            env.Services.AsReadOnly().SystemCommands.SuspendSystemDriveBitLocker(1));
    }

    [Test]
    public void ApplyThenRestore_AllTweaks_ReturnsToExactInitialState()
    {
        using var env = new TestEnvironment();
        var regBefore = env.Registry.Dump();
        var powerBefore = env.Power.Dump();
        var nvBefore = env.NvApi.Dump();
        var svcBefore = env.ServiceController.Dump();
        var tasksBefore = env.ScheduledTasks.Dump();
        var lsaBefore = env.LsaPrivileges.Dump();
        var cmdBefore = env.SystemCommands.Dump();

        var apply = env.Run(UserPreset.Custom, dryRun: false, custom: SelectCompatibleTweaks(env));
        Assert.Equal(0, apply.Count(TweakOutcome.Failed), "apply failures: " + string.Join(" | ", apply.Results.Where(r => r.Outcome == TweakOutcome.Failed).Select(r => r.TweakId + ":" + r.Message)));
        Assert.True(env.Registry.Dump() != regBefore, "apply changed nothing");
        Assert.True(env.Backup.HasBackup, "no baseline written");

        var restore = env.Orchestrator.Restore(env.Profile);
        Assert.Equal(0, restore.Count(TweakOutcome.Failed), "restore failures: " + string.Join(" | ", restore.Results.Where(r => r.Outcome == TweakOutcome.Failed).Select(r => r.TweakId + ":" + r.Message)));
        Assert.Equal(regBefore, env.Registry.Dump(), "registry not restored exactly");
        Assert.Equal(powerBefore, env.Power.Dump(), "power state not restored exactly");
        Assert.Equal(nvBefore, env.NvApi.Dump(), "nvapi state not restored exactly");
        Assert.Equal(svcBefore, env.ServiceController.Dump(), "services not restored exactly");
        Assert.Equal(tasksBefore, env.ScheduledTasks.Dump(), "scheduled tasks not restored exactly");
        Assert.Equal(lsaBefore, env.LsaPrivileges.Dump(), "LSA privileges not restored exactly");
        Assert.Equal(cmdBefore, env.SystemCommands.Dump(), "system commands not restored exactly");
        Assert.Equal("disabled", env.Network.AutoTuning, "autotuning restored");
        Assert.Equal(false, env.Network.Rss, "RSS restored");
        Assert.False(env.Backup.HasBackup, "baseline should be archived after full restore");
        Assert.True(Directory.GetFiles(env.BackupDir, "restored-*.json").Length == 1, "archive file missing");
    }

    [Test]
    public void ApplyTwiceWithDifferentPresets_RestoreStillReturnsToOriginal()
    {
        using var env = new TestEnvironment();
        var regBefore = env.Registry.Dump();
        var powerBefore = env.Power.Dump();

        env.Run(UserPreset.Competitive, dryRun: false);
        env.Run(UserPreset.Balanced, dryRun: false);
        env.Run(UserPreset.Custom, dryRun: false, custom: SelectCompatibleTweaks(env));
        env.Orchestrator.Restore(env.Profile);

        Assert.Equal(regBefore, env.Registry.Dump(), "registry drifted after several runs");
        Assert.Equal(powerBefore, env.Power.Dump(), "power drifted after several runs");
    }

    [Test]
    public void CreatedKeysAreDeleted_ModifiedValuesAreRewritten()
    {
        using var env = new TestEnvironment();
        env.Run(UserPreset.Competitive, dryRun: false);

        var throttling = env.Registry.GetValue(RegHive.LocalMachine, GameOptimizer.Core.Constants.RegistryPaths.PowerThrottling, "PowerThrottlingOff");
        Assert.Equal(1L, throttling?.AsNumber, "PowerThrottlingOff applied");

        env.Orchestrator.Restore(env.Profile);
        Assert.False(env.Registry.KeyExists(RegHive.LocalMachine, GameOptimizer.Core.Constants.RegistryPaths.PowerThrottling), "app-created key must be removed");
        Assert.Equal(20L, env.Registry.GetValue(RegHive.LocalMachine, GameOptimizer.Core.Constants.RegistryPaths.MultimediaSystemProfile, "SystemResponsiveness")?.AsNumber, "SystemResponsiveness rewritten to 20");
    }

    [Test]
    public void SnapshotIsPersistedBeforeApply_EvenIfLaterTweakExplodes()
    {
        using var env = new TestEnvironment();
        var catalog = new GameOptimizer.Core.Contracts.ITweak[] { new GameOptimizer.Tweaks.Memory.MmcssTweak(), new ExplodingTweak(), new GameOptimizer.Tweaks.SystemOps.BackgroundBloatTweak() };
        var orchestrator = new TweakOrchestrator(catalog, env.Services, env.Backup, env.Log);
        var report = orchestrator.Apply(env.Profile, UserPreset.Balanced, orchestrator.BuildPlan(env.Profile, UserPreset.Balanced), new ApplyOptions());

        Assert.Equal(TweakOutcome.Applied, report.Results[0].Outcome);
        Assert.Equal(TweakOutcome.Failed, report.Results[1].Outcome);
        Assert.Equal(TweakOutcome.Applied, report.Results[2].Outcome, "fault isolation: next tweak still runs");

        var onDisk = JsonBackupStore.Deserialize(File.ReadAllText(Path.Combine(env.BackupDir, "baseline.json")));
        Assert.True(onDisk.Snapshots.ContainsKey("mem.mmcss") && onDisk.Snapshots.ContainsKey("sys.bgbloat"), "snapshots on disk");
        Assert.Equal(20L, onDisk.Snapshots["mem.mmcss"].Registry.First(r => r.ValueName == "SystemResponsiveness").Number, "original value stored");
    }

    [Test]
    public void AllAlreadyOptimalOrSkipped_DoesNotCreateBaselineOrSetHasBackup()
    {
        using var env = new TestEnvironment();
        env.Registry.Seed(RegHive.LocalMachine, GameOptimizer.Core.Constants.RegistryPaths.PriorityControl, GameOptimizer.Core.Constants.RegistryPaths.Win32PrioritySeparation, RegValue.DWord(0x2));
        var catalog = new GameOptimizer.Core.Contracts.ITweak[]
        {
            new GameOptimizer.Tweaks.Cpu.PrioritySeparationTweak(),
            new GameOptimizer.Tweaks.Cpu.GameModeTweak(),
        };
        var orchestrator = new TweakOrchestrator(catalog, env.Services, env.Backup, env.Log);
        var plan = orchestrator.BuildPlan(env.Profile, UserPreset.Balanced);

        var report = orchestrator.Apply(env.Profile, UserPreset.Balanced, plan, new ApplyOptions());
        Assert.Equal(2, report.Count(TweakOutcome.AlreadyOptimal), "both tweaks already optimal");
        Assert.False(env.Backup.HasBackup, "HasBackup must remain false when nothing mutated");
        Assert.False(File.Exists(Path.Combine(env.BackupDir, "baseline.json")), "baseline.json must not linger when empty");
    }

    [Test]
    public void BackupDocument_RoundTripsAllValueKinds()
    {
        var doc = new BackupDocument { MachineName = "PC" };
        var snap = new TweakSnapshot { TweakId = "t" };
        snap.Registry.Add(RegistryValueSnapshot.From(RegHive.LocalMachine, @"A\B", "dw", true, RegValue.DWord(0xFFFFFFFF)));
        snap.Registry.Add(RegistryValueSnapshot.From(RegHive.CurrentUser, @"A\B", "sz", true, RegValue.Text("Medium")));
        snap.Registry.Add(RegistryValueSnapshot.From(RegHive.LocalMachine, @"A\B", "multi", true, new RegValue(RegKind.MultiString, new[] { "a", "b" })));
        snap.Registry.Add(RegistryValueSnapshot.From(RegHive.LocalMachine, @"A\B", "bin", true, new RegValue(RegKind.Binary, new byte[] { 1, 2, 3 })));
        snap.Registry.Add(RegistryValueSnapshot.From(RegHive.LocalMachine, @"A\New", "missing", false, null));
        snap.Data["ActiveScheme"] = Guid.Empty.ToString();
        doc.Snapshots["t"] = snap;
        doc.AppliedOrder.Add("t");

        var back = JsonBackupStore.Deserialize(JsonBackupStore.Serialize(doc));
        var r = back.Snapshots["t"].Registry;
        Assert.Equal(0xFFFFFFFFL, r[0].ToRegValue()!.AsNumber);
        Assert.Equal("Medium", r[1].ToRegValue()!.AsText);
        Assert.Equal("a|b", string.Join("|", (string[])r[2].ToRegValue()!.Data));
        Assert.Equal("1,2,3", string.Join(",", (byte[])r[3].ToRegValue()!.Data));
        Assert.True(r[4].ToRegValue() is null && !r[4].KeyExisted && !r[4].ValueExisted, "absent value preserved as absent");
        Assert.Equal(RegHive.CurrentUser, r[1].Hive);
        Assert.Equal(Guid.Empty.ToString(), back.Snapshots["t"].Data["ActiveScheme"]);
    }

    [Test]
    public void CorruptBaseline_RefusesToApply()
    {
        using var env = new TestEnvironment();
        Directory.CreateDirectory(env.BackupDir);
        File.WriteAllText(Path.Combine(env.BackupDir, "baseline.json"), "{ not json");
        var report = env.Run(UserPreset.Balanced, dryRun: false);
        Assert.Equal(0, env.Registry.WriteCount, "must not modify anything without a trustworthy baseline");
        Assert.Equal(TweakOutcome.Failed, report.Results.Single().Outcome);
    }

    [Test]
    public void RestoreWithoutBackup_IsNoOp()
    {
        using var env = new TestEnvironment();
        var report = env.Orchestrator.Restore(env.Profile);
        Assert.Equal(0, report.Results.Count);
        Assert.Equal(0, env.Registry.WriteCount);
    }

    [Test]
    public void RestorePoint_RequestedOnlyForRealRun()
    {
        using var env = new TestEnvironment();
        var plan = env.Orchestrator.BuildPlan(env.Profile, UserPreset.Balanced);
        env.Orchestrator.Apply(env.Profile, UserPreset.Balanced, plan, new ApplyOptions { DryRun = true, CreateRestorePoint = true, TweakOptions = env.Options });
        Assert.Equal(0, env.RestorePoint.Calls, "no restore point for dry-run");
        env.Orchestrator.Apply(env.Profile, UserPreset.Balanced, plan, new ApplyOptions { CreateRestorePoint = true, TweakOptions = env.Options });
        Assert.Equal(1, env.RestorePoint.Calls, "restore point for real run");
    }
}
